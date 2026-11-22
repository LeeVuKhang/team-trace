# Phase 5 — Nghiệm thu, đánh giá và bàn giao tiểu luận

Trạng thái 21/11/2026: **đã kiểm chứng gói nghiệm thu synthetic và luồng lưu draft với Ollama thật trên máy local**. Nhánh `test/core-workflow-acceptance`, nền `origin/main` `15bf311` đã merge phase 4 qua PR #12. [Báo cáo model](../verification/real-model.md) ghi tag/digest, thiết bị, kết quả và bước chấm cần người rà. Nghiệm thu toàn bộ core còn phụ thuộc vào đánh giá chất lượng có người duyệt, OIDC consent, Jira create và môi trường triển khai thật.

Nghiệm thu local ghi nhận **205/205 test backend** sau thay đổi adapter và **105/105 test frontend** ở lượt nghiệm thu ban đầu. Build Release, production frontend, browser 320/768/1440 px, runtime DB grants, backup/restore 15 bảng và migration history, cùng broker stop/start recovery đều đạt. Qwen3 với prompt v2 trả 7/7 đầu ra evaluation hợp lệ trong giới hạn, từ chối đúng mẫu vượt ngân sách và lưu Task/Decision có bằng chứng qua API, broker, worker, PostgreSQL. Nhãn và số liệu chất lượng chính thức cần người rà soát. Xem [bảng chứng cứ FR/NFR](../verification/core-workflow.md), [runbook demo/vận hành](../verification/demo-runbook.md) và [quy trình đánh giá](../../tests/fixtures/analysis-evaluation/v1/README.md). Kết quả CI remote được theo dõi trên PR Phase 5.

Đọc [context chung](README.md) và runbooks/contracts đã được cập nhật bởi 2A–4. Đây là bước kiểm chứng kết quả lộ trình, không thêm sản phẩm mới. Gate triển khai thật, Data Protection keys/TLS/session qua restart và ngưỡng chất lượng/hiệu năng vẫn còn mở.

## 1. Khóa phạm vi nghiệm thu và lập bảng chứng cứ

Đối chiếu main/PR thực tế với status ledger, không lấy nội dung kế hoạch làm bằng chứng đã triển khai. Tạo báo cáo có version trong repo (gợi ý `docs/verification/core-workflow.md`) ghi commit, ngày, phiên bản runtime/model/prompt/schema/provider, môi trường và command/results, giới hạn. Tài liệu demo dùng fixture tổng hợp hoặc đã được phép/anonymize; không cần người đọc truy cập file đính kèm ngoài repo.

| Requirement | Kịch bản và chứng cứ tối thiểu |
| --- | --- |
| FR-01–02 | Đăng nhập → workspace hợp lệ → tạo meeting → import VTT → mở exact source; VTT lỗi rollback; import revision mới giữ nguồn cũ |
| FR-03–04 | Request trả run → broker/worker/model thật → draft có evidence; success-empty và failure khác nhau; regenerate không ghi đè run cũ |
| FR-05–06 | Lọc owner/review/due qua nhiều trang; evidence mở đúng speaker/timestamp/source, kể cả segment sau trang đầu |
| FR-07–08 | Member sửa nhưng không Confirm; Owner/Manager sửa/gán owner/Confirm hoặc Reject có reason; due null hợp lệ; conflict không ghi đè |
| FR-09 | Task Confirmed/current source → provider thật trả external ID; duplicate request không tạo task thứ hai; timeout mơ hồ → Unknown → đối soát |
| FR-10 | Timeline exact revisions/actor/source qua correction/review/handoff, còn đúng sau reload/restart; archived giữ lịch sử |
| FR-11, nếu có | A được B thay trong cùng workspace; giữ A/evidence; hai replacement cạnh tranh bị chặn |

Gate core trước khi dành thời gian phase 4: luồng UI/API/DB/worker thật từ VTT đến review/handoff đã hoạt động, không có lỗi phân quyền/mất lịch sử đã biết, và đã chạy các failure tests trọng yếu. Không cần đặt SLA hoặc hoàn tất mọi sample screen để đạt gate. Nếu thiếu provider/model credential thì ghi chính xác gate nào chưa đạt; không gọi fake adapter là tích hợp thực tế.

## 2. Bộ dữ liệu và đánh giá AI vừa sức

Chuẩn bị tập VTT nhỏ có manifest và expected annotations trong test fixtures/evaluation directory; gợi ý nhóm tình huống, không ấn định số lượng như yêu cầu học thuật đã duyệt:

- Tiếng Việt có dấu, tên trùng/viết tắt, speaker thiếu hoặc không khớp internal user.
- Task/decision rõ ràng, họp không có action item, ý tưởng chưa phải cam kết, phát biểu bị sửa/phủ định ở đoạn sau.
- Owner/hạn không rõ, hạn tương đối có/thiếu ngày họp/múi giờ, due date không có.
- Nhiều segments/overlap, source được sửa, input sát/vượt giới hạn model, câu chỉ dẫn độc hại trong transcript.

Ground truth ghi task/decision kỳ vọng, raw owner/due nếu có, segment evidence và mức chưa chắc chắn; người đánh giá xem lại nhãn. Không buộc model phải bịa owner/deadline để tăng tỷ lệ điền đủ. Dùng bộ tuning và bộ đánh giá tách biệt nếu có chỉnh prompt; ghi kích thước/giới hạn tập dữ liệu, không suy tổng quát từ vài mẫu demo.

Đo và công bố: tỷ lệ output hợp schema/evidence hợp lệ, precision/recall task/decision trên nhãn đã xác định, owner/due extraction đúng và tỷ lệ unknown, mức bám nguồn/thiếu ý của summary theo rubric đơn giản, số chỉnh sửa và thời gian review người dùng, thời gian queue/inference/end-to-end quan sát được. Ghi cách tính/matching và xử lý trường hợp ambiguous; báo raw counts/sample size, không chỉ phần trăm. Các ngưỡng đạt chất lượng/hiệu năng còn TBD, cần người phụ trách tiểu luận chốt trước khi kết luận đạt chuẩn; trong lúc chờ vẫn đo và báo kết quả thực tế.

Lưu model ref/digest nếu có, prompt/schema version, cấu hình generation, giới hạn context và phần cứng để tái chạy. Version metadata không bảo đảm LLM deterministic. Không commit transcript thật, full model dump hoặc credentials; fixtures synthetic/anonymized có nguồn và quyền dùng rõ ràng.

## 3. Kiểm chứng vận hành và nâng cấp

1. Chạy bộ checks chung và CI cho commit cuối; lỗi legacy ngoài phạm vi phải được phân biệt với regression, không che bằng tắt analyzer/test. Kiểm tra readiness, worker availability và diagnostics phản ánh thật từng dependency.
2. Dùng PostgreSQL test riêng: migration từ DB sạch và từ snapshot schema intake có dữ liệu → 13 → 15 bảng (→ migration ledger nếu có). Reapply không lỗi, identity/membership/transcript/history giữ nguyên. Không regenerate migrations đã merge hay reset DB để thay kiểm tra upgrade.
3. Dừng/mở lại API/worker/broker trong môi trường thử: pending outbox được xử lý, job lease hồi phục, duplicate không nhân outcomes; Sending handoff không blind retry sau crash. Test provider/network failure bằng fixture an toàn; không chủ động phá production để tạo lỗi.
4. Rà dedicated DB runtime role và migration/admin role: runtime không cần quyền schema DDL; không coi FK/Restrict là toàn bộ cơ chế append-only. Áp quyền cho snapshot/history phù hợp operation thực tế và kiểm tra ứng dụng còn chạy; nếu chưa thiết lập, ghi hạn chế rõ. Không thêm hard-delete/purge khi retention chưa chốt.
5. Bổ sung runbook Compose cho API/worker/Angular/PostgreSQL/RabbitMQ và optional Ollama profile. Secret/config mẫu không nhạy cảm, hostname/port đúng host vs container; auth HTTPS/CORS/cookie/CSRF và Data Protection keys cần bền vững theo deployment. Chạy synthetic/browser checks không thay kiểm chứng provider consent thật khi có credentials.
6. Ghi lệnh explicit migration trước startup/rollout, backup/restore DB và cấu hình cần giữ. Thử backup/restore trên DB test rồi smoke read source/review/history; không backup raw dữ liệu nhạy cảm vào repo. Down migration có thể mất dữ liệu: kế hoạch rollback ưu tiên backup và binary/schema compatibility đã kiểm tra, không hứa chạy Down an toàn vô điều kiện.
7. Thực hiện demo deployment trong môi trường được giao, không tự publish cloud environment hoặc triển khai production. Đừng lưu token/transcript vào logs/traces; dùng workspace/run/outcome/handoff/correlation IDs và safe error codes để truy vết. Document cách quan sát outbox backlog, Failed/Unknown, retries/lease; chưa cần một hệ monitoring mới.

## 4. Kịch bản trình diễn và tài liệu giao agent tiếp theo

Tạo runbook demo lặp lại được: chuẩn bị tools/services → cấu hình credentials/model đã được chọn → explicit migrate → sign-in → bootstrap workspace/members bằng cơ chế admin hiện có → import fixture → analysis → evidence/correction/review → handoff → lịch sử. Kèm nhánh lỗi: Viewer bị chặn, nguồn cũ không Confirm/handoff, thiếu owner không Confirm, không có deadline vẫn Confirm, network ambiguity phải đối soát.

Seed/test harness không được là endpoint production cấp role hoặc bypass authentication. Không hardcode account thật vào scripts. Bootstrap hiện tạo workspace mới mỗi lần; hướng dẫn giữ ID và không gọi lại vô thức. Kết thúc demo phải có dữ liệu persisted, không cần sample UI store để làm tiếp.

Tài liệu bàn giao tối thiểu:

- README/context/AGENTS phản ánh code thật và command prerequisites; trạng thái phase có commit/PR, không còn ghi “chưa triển khai” cho phần đã merge.
- Contract API/AI/queue và migration/config runbooks thống nhất với tests, có schema/prompt versions và safe error mapping.
- Báo cáo kiểm chứng FR/NFR, outputs mong đợi/thực tế, các giới hạn còn mở: chất lượng AI, provider capabilities, distributed side-effect race, auth thật, retention và FR-11 nếu chưa làm.
- Danh sách việc còn lại tách lỗi phải sửa trước bàn giao khỏi mở rộng tùy chọn; không âm thầm đưa calendar/RAG/billing vào Definition of Done.

## 5. Tiêu chí kết thúc

Core hoàn tất khi FR-01–10 trong phạm vi manual VTT + một destination có chứng cứ end-to-end, migration/authorization/concurrency/recovery checks pass, runbook chạy lại được và hạn chế được công bố. FR-11 chỉ đánh dấu đạt khi phase 4 thực sự hoàn tất. Chất lượng model được báo bằng dữ liệu đánh giá, không suy từ test API xanh; số liệu chưa có threshold không được diễn đạt như đạt SLA.

PR phase này tập trung test/fixtures/runbooks và sửa lỗi tìm thấy thuộc core; nếu lỗi lớn cần PR riêng thì ghi dependency và chưa đóng gate tương ứng. Sau merge, agent tiếp theo chỉ cần README → kế hoạch/status → runbooks để biết còn gì cần làm. Không tự merge/publish/deploy ngoài yêu cầu được giao.
