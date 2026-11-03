# Phase 4 — Decision Ledger, tùy chọn sau core

Trạng thái: **chưa chọn triển khai**. Đọc [context chung](README.md), UC-07, ERD self-reference và review transaction 2B. Nhánh `feat/decision-ledger`. Đây là bước 4 thứ yếu FR-11 trong lộ trình gốc; chỉ thực hiện khi được giao, core 2A–3 đã chạy được và còn thời gian. Không trì hoãn nghiệm thu core chỉ vì chưa có ledger.

## Đầu vào và kết quả

Phase 2A/2B đã hỗ trợ Outcome kind Decision, evidence, immutable revisions, Confirm/Reject. Ledger là một projection của **Decision + Confirmed** trong workspace, có đường mở nguồn/lịch sử và quan hệ B thay A. Không tạo bảng Decisions riêng, search vector, conflict engine hay tự động suy thay thế từ LLM.

Decision cũ vẫn giữ Confirmed và nội dung/evidence đã duyệt; “đã thay thế” là trạng thái hiển thị suy từ confirmed replacement. Không đổi review_status thành một enum thứ tư hoặc ghi đè nội dung A bằng B.

## 1. Schema và read API

1. Kiểm tra `outcome.supersedes_outcome_id` có được thêm ở 2A chưa. Nếu chưa, thêm migration; nếu đã có, chỉ bổ sung thiếu sót. Scoped self-FK `(workspace_id, supersedes_outcome_id)` tới Outcome, Restrict, CHECK không tự tham chiếu.
2. Unique partial `(workspace_id, supersedes_outcome_id)` khi review_status=Confirmed và target không null: tối đa một confirmed replacement cho A. Không unique toàn cột vô điều kiện làm cấm các draft cạnh tranh. Index/query inverse relationship lấy `supersededByOutcomeId`; không lưu hai chiều rồi phải đồng bộ.
3. Đề xuất GET `/api/workspaces/{workspaceId}/decisions` với filter effective/superseded/all, meeting và cursor; detail dùng outcome/history API. Effective là Confirmed Decision chưa có Confirmed Decision khác supersede nó. Mỗi dòng có source/outdated/review revision, target/replacement và thời điểm/actor duyệt; cross-meeting trong cùng workspace hợp lệ.

## 2. Luồng thay thế và concurrency

Giữ luật không sửa nội dung/trạng thái terminal. Cách nhỏ nhất: người dùng tạo hoặc chọn **Draft Decision B**, xem A, rồi Confirm B với `supersedesOutcomeId=A` và `expectedTargetVersion`, bên cạnh version/revision/source của B. UI cho preview intent nhưng không mutate A. Gán liên kết và Confirm B trong cùng transaction; không thêm endpoint sửa link của B đã Confirmed. Nếu đã lỡ Confirm B độc lập, tạo đề xuất mới có evidence theo quy trình thay vì viết lại lịch sử.

Trong transaction:

1. Actor là Owner/Manager active; workspace và meeting của B còn cho phép mutation. B Draft, đủ điều kiện Confirm 2B, nguồn B hiện hành.
2. A và B khác ID, cùng workspace, đều Decision; A Confirmed, chưa có confirmed replacement. A có thể thuộc meeting khác; giữ đúng source/evidence của từng outcome, không bắt evidence của B trỏ source A.
3. Lock Workspace trước; nếu khóa nhiều Meeting/Outcome, lấy theo thứ tự ID ổn định trong từng loại để tránh deadlock. Re-read target/replacement dưới lock, kiểm tra expected versions; traverse self-reference để ngăn cycle và chặn dữ liệu lỗi đã có, không dựa UI kiểm tra.
4. Lưu B.supersedesOutcomeId, Confirm B + terminal activity trỏ exact revision, metadata target rõ ràng, tăng version B cùng transaction. Không sửa title/body/evidence/review event của A. Self-FK là quan hệ chính; metadata không thay FK.
5. Unique violation do hai B/C cùng thay A → 409 `DecisionAlreadySuperseded`, rollback toàn transaction, outcome thua vẫn Draft. Không tự đổi target sang replacement vừa xuất hiện hoặc tự Confirm độc lập. Target chain A ← B ← C hợp lệ, một replacement có thể tiếp tục được thay sau đó.

Chỉ người dùng xác nhận quan hệ thay thế; similarity không quyết định nghiệp vụ. Nguồn A có revision mới không tự xóa hiệu lực quyết định đã duyệt; hiển thị outdated lịch sử. Điều kiện nguồn hiện hành áp cho proposal B khi Confirm, không viết lại nguồn A để khớp B.

## 3. UI và kiểm thử

Thêm ledger trong workspace thật, filter current/replaced/all, chi tiết evidence, đường trước/sau trong chuỗi; cho chọn target A từ Decision Confirmed đang có hiệu lực và Confirm draft B. Viewer/Member xem được; chỉ Owner/Manager thay thế. Giữ lối xem A sau khi B thành công; không áp dụng flow này cho task đã handoff.

Tests: Decision filter loại draft/rejected/task; self/cross-workspace/cycle bị chặn; A/B khác meeting cùng workspace hợp lệ; Task/Summary không được làm target/replacement; hai replacement cạnh tranh chỉ một Confirm; terminal review không bị nhân đôi; stale target/B version conflict; A ← B ← C hiển thị đúng; source/evidence A không đổi; pagination và role/CSRF. Chạy DB integration với unique partial index thật, frontend checks và browser luồng thay thế/reload/history.

Done khi nghiệp vụ/constraint/race/UI tests pass và context/status ghi FR-11 đã thực hiện với bằng chứng. Nếu phase bị bỏ qua, ghi “FR-11 thứ yếu chưa triển khai” trong nghiệm thu, không giả lập ledger bằng sample store để báo hoàn thành. Bàn giao phase 5 các ca supersede và migration mới, không mở rộng RAG.
