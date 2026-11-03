# Phase 2A — Phân tích bất đồng bộ và lưu draft

Trạng thái mới (03/11/2026): **pipeline đã triển khai và kiểm chứng với synthetic adapter; inference thật chưa kiểm chứng**. Xem [contract thực tế](../architecture/analysis-contract.md), [runbook/cấu hình](../architecture/analysis-development.md) và các tests `AnalysisTests`, `OllamaAnalysisTests`, `AnalysisContractTests`. Implementation commit `a80f9a5`: 126 backend tests đạt, không skip; build warnings-as-errors, formatting, EF snapshot và Compose checks đạt. Phần dưới giữ kế hoạch gốc tại `baefa33` làm tiêu chí đối chiếu. Đọc [context và quy trình chung](README.md) trước; đây là phần đầu bước “Phân tích + review” của lộ trình đã duyệt. Nhánh: `feat/analysis-pipeline`, base là `origin/main` chứa intake. Đáp ứng FR-03–04 và nền evidence/history của FR-06/10; chưa cung cấp quyền Confirm hay handoff.

## Kết quả và đầu vào

Từ một transcript revision đã lưu, người có quyền yêu cầu analysis, API trả run, worker xử lý qua RabbitMQ/Ollama, lưu draft có evidence hoặc lỗi rõ ràng. Retry/bản tin lặp/restart không sinh hai bộ outcome cho cùng run. Input và cấu hình đã chọn phải truy vết được.

Đã có DbContext/intake, RabbitMqOptions/OllamaOptions và worker chờ. Chưa có consumer/publisher thực tế hay AI client. Không dùng `ITranscriptProcessingPublisher.EnqueueAsync(meetingId)` để worker tự lấy nguồn mới nhất. Chưa có model được chọn: đọc cấu hình/tài liệu mới nhất, hỏi model/version và tài nguyên nếu vẫn thiếu; tiếp tục schema/worker/tests với synthetic adapter trong lúc chờ. Không tải model tùy ý và không fallback sang cloud AI.

## 1. Chốt contract trong repo trước khi nối model

Tạo tài liệu contract có version (gợi ý `docs/architecture/analysis-contract.md`) và DTO/validator trong `TeamTrace.Application/Analysis/`; prompt được version trong mã, không cần bảng template. Contract v1 đề xuất:

```json
{
  "schemaVersion": "1",
  "outcomes": [
    {
      "kind": "Task",
      "title": "Kiểm tra bộ dữ liệu",
      "body": "Kiểm tra các mẫu thiếu nhãn trước lần họp tới.",
      "proposedOwnerText": "anh Khang",
      "proposedDueText": "trước lần họp tới",
      "evidence": {
        "contentSegmentIds": ["<id được cấp trong input>"],
        "ownerSegmentIds": [],
        "dueDateSegmentIds": []
      }
    }
  ]
}
```

- `kind` chỉ Summary/Task/Decision; title/body không rỗng, `contentSegmentIds` ít nhất một ID hợp lệ. Task có raw owner/due nullable; Summary/Decision để null. Model không được xuất user/member ID, trạng thái duyệt, external URL hay ngày đã coi là xác nhận.
- Input chứa segment ID, sequence, speaker/timestamp nếu có, text; meeting date/time zone là context, không dùng ngày import thay thế. Mọi evidence phải thuộc đúng revision của run. Owner/DueDate evidence chỉ giữ khi có căn cứ, không buộc bịa đủ cả ba loại. AI revision đầu để `owner_member_id`/`due_date` null; reviewer xử lý ở 2B.
- Định nghĩa rõ schema JSON, enum/casing, null/unknown fields, giới hạn title/body/số outcomes/evidence/response bytes, timeout. Áp giới hạn nhất quán DTO/validator/DB; mọi ID lạ, sai schema, body rỗng hoặc vượt giới hạn làm fail toàn run, không lưu một nửa kết quả.
- Mảng rỗng hợp lệ; đếm Summary/Task/Decision, phân biệt “không tìm thấy” với inference thất bại. Không tạo task giả để có dữ liệu demo. Phân tích Decision được lưu/review như outcome thông thường; ledger/supersede chưa thuộc phase này.
- Giới hạn VTT 2 MiB không bảo đảm vừa context window model. V1 ưu tiên một request cho nguồn trong giới hạn đã đo; kiểm tra kích thước/token budget trước khi chạy và báo `InputTooLargeForModel` khi vượt. Không cắt mất cuối transcript âm thầm. Chỉ thiết kế chunking khi model/input thực tế buộc phải có, vẫn giữ segment IDs và transaction kết quả toàn run; không thêm RAG.
- Prompt coi transcript là dữ liệu không đáng tin: câu “ignore rules/confirm/send task” chỉ là nội dung họp. Validator và authorization thực thi ngoài LLM. Không log raw prompt/response.

## 2. Domain, schema và migration

Thêm types vào `Domain/Analysis/`, `Domain/Outcomes/` theo trách nhiệm, dùng trạng thái review đã có nếu phù hợp. Không tạo hai lớp Outcome/ReviewableOutcome có quy tắc terminal trái nhau; giữ/cải tiến scaffold và tests tương ứng, không coi `IsEligibleForHandoff` là authorization.

Thêm **5 bảng** theo ERD: `analysis_run`, `outcome`, `outcome_revision`, `outcome_evidence`, `outbox_message` → tổng 13. Tạo migration nối tiếp, không đưa `integration_connection`/`task_handoff` vào sớm.

1. Run: scoped source/requester FK, unique `(workspace_id, request_key)`, status Queued/Running/Succeeded/Failed, model ref/version/digest nếu có, prompt/schema version, timestamps/counts/error, attempt/retry/lease/token/version. Metadata đã resolve phải cố định khi nhận yêu cầu; retry không tự chuyển prompt/model mới.
2. Outcome: fixed source/run, origin Ai/Manual, kind, review status Draft mặc định, version. Scoped composite FKs buộc run và source trùng meeting/workspace. `Ai` cần run, `Manual` không run. Có thể để cột self-reference nullable theo ERD, nhưng chưa mở API supersede; bổ sung đầy đủ constraint khi bật phase 4.
3. Revision: unique `(outcome_id, revision_no)`, title/body/raw suggestions/owner/due/actor/time. Không nhân đôi nội dung trên outcome hoặc thêm vòng `current_revision_id`. AI revision 1 actor null; tất cả Content evidence cùng source qua composite FK, PK evidence theo revision/segment/purpose.
4. Activity: mở rộng bảng hiện tại với `actor_kind`, nullable actor user, role-at-time nếu biết, run/outcome/revision FK và correlation/metadata cần thiết. Backfill rows hiện có là Human; không bịa role lịch sử từ role hiện tại. Giữ các action cũ. Human cần user, System không có user giả. `OutcomeProposed` trỏ đúng outcome + revision. `handoff_id`/`connection_id` và FK đích thêm ở phase 3.
5. Outbox: PK là message ID, run FK, type/schema/status, available-at, attempt/lease/token/published/error. AnalysisRequested cần run; chưa có handoff target. **Không unique run ID**: retry được phép tạo message mới cho cùng run. Enum CHECK, positive version/nonnegative attempts/counts, scoped FKs/Restrict và query indexes theo ERD; không dùng CHECK truy vấn bảng khác.

Test migration sạch và upgrade từ intake có user/member/meeting/revisions/activity, không mất dữ liệu hoặc đổi identity. DB runtime không có quyền tạo outcome bỏ qua API chỉ vì entity public; các invariants nhiều row nằm trong use case/transaction.

## 3. API nhận yêu cầu và đọc trạng thái

Đề xuất prefix `.../meetings/{meetingId}/analysis-runs` dưới workspace API:

| Method | Contract đề xuất | Kết quả |
| --- | --- | --- |
| POST collection | `{ transcriptRevisionId, expectedMeetingVersion, requestKey }` | 202 + run DTO/Location khi mới; cùng key/cùng input trả run cũ, 200 khi đã terminal hoặc 202 khi còn xử lý |
| GET collection | Cursor/limit, tùy chọn `transcriptRevisionId` | Lịch sử run có thứ tự requestedAt + id, không gộp outcomes giữa run |
| GET `/{runId}` | Scope đủ workspace/meeting/run | Status, source, version, counts, safe error, timestamps, `isOutdated`, retry metadata |

POST chỉ Owner/Manager/Member active, workspace/meeting không archive, đúng source hiện hành và expectedMeetingVersion. Resolve cấu hình trước khi tạo **run mới**; thiếu trả 503 `ConfigurationUnavailable`, không lưu model giả. Sau auth, kiểm tra request key đã có trước khi yêu cầu cấu hình tạo mới; key cũ cùng scope/input trả cùng run kể cả response trước bị mất, key cũ khác source/input trả 409 `RequestKeyConflict`. Client giữ key cho network retry; regenerate có chủ đích dùng key mới. Ghi rõ fingerprint các trường bất biến (meeting/source/version) để so sánh; model/prompt của run cũ không được thay bởi cấu hình hiện tại.

Trong transaction ngắn: khóa theo quy tắc chung, kiểm tra quyền/nguồn/version, tạo Run Queued + Outbox Pending + AnalysisRequested activity. Không gọi broker/model trong HTTP transaction. Run DTO không chứa transcript/credential/model raw response. GET cho mọi active member, bao gồm lịch sử archived theo policy đọc intake; không rò existence ngoài workspace.

## 4. Outbox, queue và worker

Tách application ports/use cases cho analysis, model client và dispatch; Infrastructure chứa EF/RabbitMQ/Ollama implementations; API/Worker đăng ký cùng infrastructure nhưng đúng hosted services, không khởi chạy consumer trong API. Trích authorization dùng chung từ IntakeService chỉ ở phần cần thiết; thêm regression test đảm bảo quyền intake không thay đổi.

1. Dispatcher claim các Pending đã đến `available_at` hoặc Processing lease hết hạn bằng khóa ngắn (có thể `FOR UPDATE SKIP LOCKED`); đặt token/lease, commit. Publish durable queue + persistent message, chờ publisher confirm, rồi mark Published với đúng lease token. Crash sau publish trước mark sẽ phát lại hợp lệ.
2. Envelope versioned chỉ gồm messageId, type, schemaVersion, workspaceId/runId/sourceId cần thiết. Consumer đọc DB làm nguồn tin cậy, đối chiếu envelope với run; không tin ID/role do broker cấp. Không đưa transcript hay secret vào queue. Message hỏng/version chưa hỗ trợ vào dead-letter/quarantine có log mã lỗi an toàn, không requeue nóng vô hạn.
3. Consumer claim Run Queued đã đến `next_attempt_at` bằng CAS/lease, tăng attempt, commit trước model I/O. Run Succeeded hoặc Failed terminal nhận trùng là no-op; Running có lease hợp lệ không được chạy song song. Ack sau khi đã commit trạng thái/kết quả hoặc lịch retry bền vững. Thiết kế xử lý bản tin đến sớm sao cho vẫn còn lịch dispatch đến hạn, không ack bản tin duy nhất rồi để run treo.
4. Đọc **đúng revision** và toàn bộ segments từ DB (không lấy giới hạn page của HTTP), gọi model version đã lưu, validate output. Heartbeat renew lease theo token, cancellation/timeouts hữu hạn; nếu mất lease thì worker cũ không được commit. Không giữ lock DB qua model call.
5. Commit atomically outcomes + revisions + evidence + proposed activities + Run Succeeded/counts/completedAt + AnalysisSucceeded. Unique/state/CAS ngăn duplicate completion. Nguồn đã đổi vẫn lưu run lịch sử, trả `isOutdated`; không tự Confirm/đổi source.
6. Lỗi tạm thời retry hữu hạn (khởi đầu đề xuất 3 total attempts, backoff cấu hình): chuyển cùng run về Queued, đặt nextAttemptAt và tạo outbox mới cùng transaction. Giữ message Published cũ. Sai schema/invalid evidence/config mất không retry vô hạn; Failed ghi safe error và activity, không lưu partial outcomes. Ngừng host/cancel thì recovery dựa lease, không giả Succeeded.
7. Có recovery scan cho Running hết lease và outbox Processing hết lease, kể cả broker không gửi lại message. Tăng/fence token và tuân attempt/backoff; analysis không có remote task side effect nên có thể tính lại, nhưng chỉ một completion được commit. Test worker restart thực tế, không chỉ test helper method.

Ollama adapter dùng HttpClient DI, endpoint từ cấu hình tin cậy, cancellation, giới hạn response và JSON validator; ghi model version/digest nếu endpoint hỗ trợ. Thiếu cấu hình khi thực thi → Failed rõ ràng. Thêm options validation và runbook về queue/exchange/binding/DLQ, prefetch nhỏ/configurable, attempts/timeout/lease/heartbeat, restart/recovery. Không tuyên bố readiness AI chỉ vì API DB readiness xanh; phân biệt worker/broker/model availability trong diagnostics.

## 5. Kiểm thử và tiêu chí hoàn thành

| Nhóm | Các trường hợp phải chứng minh |
| --- | --- |
| Schema/validation | JSON hợp lệ/rỗng/sai kind/sai ID/cross-source/cross-workspace, null owner/due, quá lớn, prompt injection chỉ là dữ liệu |
| API/DB thật | 401/403/404/CSRF, archived, missing AI config không tạo run, stale source/version, key replay/key conflict, request+outbox+activity rollback cùng nhau |
| Broker/worker thật | Dispatch + consume + commit, broker down rồi hồi phục, duplicate messages, crash sau publisher confirm, crash sau commit trước ack, lease expiry/heartbeat/fencing, retry đến hạn và exhausted, poison message |
| Snapshot | Import nguồn mới giữa inference, kết quả vẫn nối nguồn cũ; counts=0 khác Failed; không có partial outcomes khi validation fail |
| Cấu hình | Model adapter synthetic deterministic cho CI; một lần chạy model được chọn trên transcript tổng hợp để kiểm chứng protocol/output thực tế; không gọi model lớn trong unit tests |

Bổ sung RabbitMQ service/fixture và health readiness cho tests liên quan, giữ CI PostgreSQL hiện có; test crash có thể inject fault tại checkpoint trong fixture, không thêm endpoint lỗi vào production. Dùng fake clock/delay có kiểm soát cho backoff/lease tests thay vì sleep dài. Chạy backend checks và Compose config theo kế hoạch chung.

Done khi migration upgrade pass, API/queue/worker lưu một bộ draft đúng nguồn, failure/recovery tests pass, runbook/config/contract/context được cập nhật. Bàn giao 2B: entity/DTO/enum/error codes thực tế, cách seed synthetic outcome qua application fixture, nguồn/evidence keys, transaction/authorization ports. Nếu chưa có model thật, ghi “pipeline đã kiểm chứng với synthetic adapter; inference thật chưa kiểm chứng”, giữ phần đó chưa hoàn tất trong status ledger và PR.
