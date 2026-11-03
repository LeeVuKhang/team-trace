# Phase 2B — Sửa, duyệt và lịch sử kết quả

Trạng thái mới (03/11/2026): **backend review/history/filter đã triển khai** trên `feat/outcome-review`; xem [contract API thực tế và bàn giao 2C](../architecture/outcome-review-contract.md). UI review và inference model thật chưa được kiểm chứng. Implementation `2cf2732`: 150 backend tests đạt với PostgreSQL/RabbitMQ thật, không skip; Release build warnings-as-errors, formatting, EF snapshot và Compose checks đạt. Nội dung dưới giữ kế hoạch để đối chiếu. Đọc [context chung](README.md), [phase 2A](phase-2a-analysis.md) và UC-04–05/ma trận quyền trong baseline. Nhánh `feat/outcome-review` từ main đã có schema 2A. Có thể test bằng outputs tổng hợp qua fixture khi chưa có model thật; không tuyên bố inference đã xong. Phạm vi FR-05–08/10, phần sau bước “Phân tích + review”; không handoff hoặc ledger.

## Kết quả và giới hạn

API cho phép đọc từng run/outcome/evidence, lọc task, bổ sung/sửa draft bằng revision mới, Confirm/Reject đúng nội dung đang xem và đọc lại lịch sử. `ReviewableOutcome` hiện chỉ kiểm tra Draft; phải bổ sung điều kiện thực tế trong domain/use case, không chỉ gọi `Confirm()` rồi lưu.

Không sửa nội dung confirmed, không reopen rejected, không biến manual outcome thành task tracker. Nếu cần bổ sung thiếu sót, tạo **đề xuất mới** Origin Manual, source cố định có Content evidence; giữ outcome cũ. Ledger supersede chỉ phase 4. Những thay đổi chỉ do người duyệt quyết định (owner/hạn ngoài phát ngôn) phải có reason, không giả thành evidence AI.

## 1. Read models và API đề xuất

Prefix `.../meetings/{meetingId}` dưới workspace. DTO mới theo [quy ước chung](README.md); API hiển thị có thể sử dụng thêm workspace-level list cho task filter nếu cần, nhưng vẫn dùng cùng projection/policy.

| Route | Input / behavior |
| --- | --- |
| GET `/outcomes` | Bắt buộc chọn `analysisRunId` hoặc `origin=Manual` + `transcriptRevisionId`; filter kind/reviewStatus/ownerMemberId/dueFrom/dueTo và cursor/limit. Không âm thầm trộn run |
| GET `/outcomes/{id}` | Outcome version, fixed source, run/origin, latest revision ID/no, status, contents, owner/due, evidence, isOutdated và permitted actions để UI tham khảo |
| GET `/outcomes/{id}/revisions` và `.../revisions/{revisionId}` | History và exact snapshot; không dùng nội dung latest để thay snapshot đã duyệt |
| GET `/transcript-revisions/{sourceId}/segments/{segmentId}` | Đọc evidence exact segment có scope; tránh phải tải toàn transcript hoặc chỉ tìm 200 dòng đầu |
| POST `/outcomes` | Manual draft: sourceId, expectedMeetingVersion, kind/title/body, ownerMemberId?/dueDate?, evidence có purpose, reason; tạo outcome/revision 1/activity atomic |
| POST `/outcomes/{id}/revisions` | `{ expectedVersion, expectedRevisionId, title, body, proposedOwnerText?, proposedDueText?, ownerMemberId?, dueDate?, evidence, reason }`; append, trả version/revision mới |
| POST `/outcomes/{id}/confirm` | `{ expectedVersion, expectedRevisionId, expectedTranscriptRevisionId }`; duyệt exact snapshot và trả trạng thái/version |
| POST `/outcomes/{id}/reject` | Cùng version/revision và reason bắt buộc; terminal Rejected |
| GET `/activity` | Theo meeting, cursor; actor/time/action, run/outcome/exact revision/source. Workspace timeline hiện có cần cùng DTO bảo toàn dữ liệu cũ |

Task filter phải chọn **latest revision mỗi outcome trước**, rồi lọc owner/due; không trả nhiều revision thành nhiều task, không lọc theo owner lịch sử. Due null có trạng thái lọc riêng, không coi là overdue. Outcome detail/historical snapshot hiển thị đúng member identity; nếu member đã inactive thì báo inactive, không ghi đè tên/owner lịch sử. UI manual additions hiển thị riêng theo source, không giả chúng được model sinh trong một run.

## 2. Quy tắc mutation và transaction

1. Kiểm tra internal user active, membership active, workspace/meeting tồn tại trong scope; Owner/Manager/Member sửa/bổ sung draft, chỉ Owner/Manager review. Archive chặn mutation. Domain không phụ thuộc EF/HTTP; Application phối hợp authorization, transaction và persistence qua ports. Reuse phần đã tách ở 2A, không nhân bản policy trong từng endpoint.
2. Giữ khóa Workspace → Meeting → Outcome theo thứ tự chung để đồng bộ với import nguồn/membership; kiểm tra CAS outcome.version và exact latest revision. `MAX(revision_no)+1` chỉ dùng sau khi giữ concurrency control. Không có version → validation error; stale → 409, không tự retry trên nội dung khác.
3. Correction chỉ Draft, không đổi fixed source/kind/origin/run. Title/body hợp lệ; Content evidence ≥1, mọi evidence thuộc nguồn gốc của outcome. Task owner nếu có phải thuộc workspace và active; Summary/Decision tất cả trường raw/resolved owner/due null. DueDate là date, không tự parse “thứ Sáu” khi thiếu ngày họp/ngữ cảnh. Reason ghi người dùng bổ sung trách nhiệm/hạn, owner/due evidence có thể thiếu khi quyết định là của người duyệt.
4. Append revision + evidence + `OutcomeCorrected` activity có actor và reason, tăng version trong cùng transaction. Có thể giữ history của Draft nguồn cũ, nhưng UI cảnh báo outdated và không cho Confirm; correction không chuyển nguồn ngầm. Manual mới phải chọn nguồn hiện hành. Không cập nhật/xóa revision/evidence cũ.
5. Confirm chỉ Draft, exact latest revision, nguồn còn hiện hành, nội dung/evidence hợp lệ; Task cần **một** owner member active và user chưa disabled, due optional. Summary/Decision không cần owner. Ghi status Confirmed + version + `OutcomeConfirmed` activity trỏ outcome/revision/source atomic. Nếu run cũ cùng source vẫn được xem, không lén Confirm một run mới khác.
6. Reject chỉ Draft/latest version, reason không rỗng; có thể Reject draft outdated để đóng đề xuất, không đòi nguồn còn hiện hành như Confirm. Ghi `OutcomeRejected` với exact revision. Confirmed/Rejected không append/sửa/review lại; sau mất response client đọc lại trạng thái, không tự tạo revision hoặc chuyển trạng thái khác.
7. Migration bổ sung/kiểm tra typed FK `(outcome_id, outcome_revision_id)` và unique partial terminal review trên **outcome_id**, không trên revision. Human actor bắt buộc cho review, Reject reason CHECK phù hợp; kiểm tra nghiệp vụ nhiều bảng trong transaction. Không tạo CHECK có query bảng cha. Giữ activity intake đã có, không rewrite lịch sử.

Outcome outdated được suy từ transcript revision ID so với nguồn mới nhất. Import revision mới không sửa các outcome đã Confirmed, không xóa activity; conflict giữa Confirm và import phải có một thứ tự commit rõ: nếu Confirm trước thì thành lịch sử outdated sau import, nếu import trước thì Confirm trả 409. Hai lần Confirm/Reject cạnh tranh chỉ một terminal event; owner bị deactivate trước Confirm phải làm Confirm thất bại.

## 3. Gợi ý trùng lặp và lịch sử

Baseline yêu cầu cảnh báo khi task giống cam kết đã tồn tại, không yêu cầu semantic dedup. Đề xuất nhỏ nhất: so title đã normalize khoảng trắng/case với Task Confirmed trong cùng meeting, đọc latest nội dung; trả `possibleDuplicateOutcomeIds` và tiêu chí so khớp trong read/review preview. Chỉ cảnh báo, không block/merge/auto-confirm và không khẳng định không có trùng ngữ nghĩa khi không match. Test task từ regenerate có cùng tiêu đề vẫn giữ hai ID và lịch sử riêng. Không thêm embeddings, bảng dedup hoặc RAG.

Timeline query stable time + ID, có pagination và filter meeting/outcome. Event trỏ exact revision để mở lại nội dung/evidence ở thời điểm đó. AI proposed activity actor System, analysis request actor Human, correction/review actor Human. Role-at-time chỉ ghi nếu biết lúc event phát sinh; không lấp dữ liệu lịch sử bằng role hiện tại. Diagnostics không thay thế audit nghiệp vụ.

## 4. Kiểm thử và bàn giao

| Nhóm | Chứng cứ phải có |
| --- | --- |
| Domain/use case | Draft→Confirmed/Rejected; không sửa/review terminal; Task owner bắt buộc, due null hợp lệ; Summary/Decision không nhận task fields; manual đúng nguồn/evidence |
| API + PostgreSQL | Ma trận 4 role, CSRF/user disabled/member inactive/archive, cross-workspace IDs và scoped FK, evidence nguồn khác, correct/review stale version trả 409 không ghi dở |
| Concurrency thật | Hai correction; correction vs Confirm; Confirm vs Reject; import vs Confirm; deactivate owner vs Confirm. Assert row/revision/event sau cả hai transaction, không chỉ HTTP code |
| History/filter | Revision cũ vẫn đọc đúng; unique terminal event; latest-before-filter; pagination không rò workspace; outdated vẫn đọc/Reject được, không Confirm |
| Regression | Intake 8 bảng/các API cũ và identity provisioning vẫn pass; migration upgrade từ 2A giữ data; cảnh báo duplicate không tự merge |

Chạy backend checks theo kế hoạch chung. Done khi API review/history/filter hoàn chỉnh, migration/constraints và các race tests pass, docs contract/config/context cập nhật. Bàn giao 2C một contract API thật (request/response/error/version/cursor) và fixture VTT → run → outcomes dùng trong browser tests; không yêu cầu UI tự ghép quyền từ sample store. Không đánh dấu toàn FR-05–08 hoàn tất với người dùng cho tới khi UI phase 2C nối xong.
