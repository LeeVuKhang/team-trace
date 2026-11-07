# Phase 3 — Bàn giao task tới một hệ thống thực tế

Trạng thái 03/11/2026: **đã triển khai code/schema/API/worker/UI cho Jira Cloud; kiểm chứng tạo issue thật còn pending**. Người dùng đã chọn Jira Cloud nhưng chưa có site/project/type/credentials. Xem [contract/runbook thực tế](../architecture/task-handoff.md). Nội dung kế hoạch dưới đây giữ để đối chiếu; adapter/fixture synthetic không hoàn tất FR-09. Nhánh `feat/task-handoff`, phụ thuộc 2A–2C và Task Confirmed có exact revision. Chỉ một provider, một chiều.

## Đầu vào cần xác định

Đã chọn Jira Cloud REST v3. Còn thiếu base URL tin cậy, project/type cho phép tạo task, credential được cấp, quy tắc assignee và tài khoản test có quyền. Không giả định site thực tế có idempotency hoặc search đủ để chứng minh chưa tạo; Unknown chỉ được đối soát bằng bằng chứng server kiểm tra.

Trong lúc thiếu đầu vào, có thể làm state machine/schema/ports/contract tests/UI states bằng fake adapter. Adapter giả chứng minh contract, **không hoàn tất FR-09**. Việc kiểm chứng tạo task bên ngoài cần nằm trong phạm vi được giao và một project test được chỉ định; không tự gửi dữ liệu meeting thật để demo.

## 1. Schema, connection và bảo mật

Thêm `integration_connection`, `task_handoff` theo ERD → tổng 15 bảng; mở rộng outbox/activity với typed handoff/connection FK + scope CHECK đúng message/action. Migration upgrade từ 13 bảng phải giữ run/outcome/history và outbox cũ. Không bỏ FK cuối cùng vì các bảng chưa tồn tại ở phase 2A.

- Connection có provider/baseUrl/configuration/credentialRef/status/version/creator/time. JSON config chỉ chứa project/type và mapping đã xác minh cần thiết; không chứa token. Chưa cần bảng credential hoặc bảng integration tổng quát.
- CredentialRef trỏ cấu hình/secret store của deployment. Owner được chọn reference đã được admin cấp cho workspace; không cho nhập tên env/path tùy ý để đọc secret workspace khác. Không hiển thị token trong DB/API/UI/log; missing credential là unavailable, không giả kết nối thành công sau khi Save.
- Chỉ Owner tạo/disable/cập nhật connection. Chỉ public projection gồm provider/đích/status cho người có quyền đọc; không trả credential ref/config nhạy cảm trong list workspace thông thường. Hạn chế base URL scheme/host theo provider/deployment tin cậy, tránh SSRF qua URL tùy ý; external URL trả về cũng phải validate trước khi render/link.
- Đổi provider/host/project/type tạo connection mới, không mutate đích của retry cũ. Credential rotate có thể qua cùng ref; disable phải chặn send mới. Payload snapshot của handoff đã tạo không đổi theo chỉnh sửa connection.
- Handoff lưu exact confirmed outcomeRevision, requester, idempotency key, payload snapshot không token, status/attempts/lease/token/nextAttempt/version/external ID/URL/timestamps/error. Unique `(workspace_id,idempotency_key)` và `(outcome_id,connection_id)`; scoped composite FK; Succeeded cần verified external ID + completedAt.

## 2. Port và API đề xuất

Mở rộng `Application/Abstractions/Integrations/ITaskDestinationAdapter.cs` thành capability/create/reconcile contract có DTO trung lập. Kết quả phân biệt Success, DefinitelyNotCreated, Ambiguous; provider-specific HTTP mapping nằm trong Infrastructure. Không dùng một boolean `success` để quyết định retry mọi lỗi. Không tái dùng `ReviewableOutcome.IsEligibleForHandoff` như đủ điều kiện gửi.

| API dưới `/api/workspaces/{workspaceId}` | Contract / quyền |
| --- | --- |
| GET `/integration-connections` | Projection an toàn để chọn đích; config quản trị qua endpoint Owner riêng nếu cần |
| POST `/integration-connections`, PATCH `/{id}` | Owner, CSRF, validate trusted target/reference; update có expectedVersion; đổi đích tạo connection khác |
| POST `/meetings/{meetingId}/outcomes/{outcomeId}/handoffs` | Owner/Manager; `{ connectionId, expectedOutcomeVersion, outcomeRevisionId, idempotencyKey }`; 202 với DTO/Location khi Pending |
| GET `/meetings/{meetingId}/outcomes/{outcomeId}/handoffs` và `.../handoffs/{id}` | Active member đọc history/status/verified external link; không token/provider raw body |
| POST `.../handoffs/{id}/retry` | Owner/Manager, expectedVersion + reason; chỉ Failed chắc chắn chưa tạo và còn điều kiện hợp lệ; dùng cùng row/key/payload |
| POST `.../handoffs/{id}/reconcile` | Owner/Manager, expectedVersion; kiểm tra Unknown bằng provider lookup hoặc tham chiếu do người có quyền cung cấp và được server xác minh |

Reconcile không phải endpoint “mark success” nhận externalId tùy ý. Nếu provider không có lookup đủ tin cậy, giữ Unknown và ghi yêu cầu kiểm tra thủ công; chỉ cho tiếp tục retry khi có bằng chứng đủ kết luận chưa tạo, có actor/reason trong audit. Sau khi xác minh đã tạo thì ghi Succeeded/external ID, không gửi lại. Reconcile sau khi quyền gửi bị thu hồi có thể do Owner/Manager hiện tại xử lý lịch sử, không giả requester ban đầu vẫn có quyền.

## 3. Request transaction và payload snapshot

1. Sau auth, khóa Workspace → Meeting → Outcome → Handoff. Kiểm tra workspace/meeting không archive, Task Confirmed, exact revision trùng terminal review activity, source hiện hành, owner membership và user active, connection đúng workspace/Enabled/đúng đích, actor hiện tại có quyền.
2. Kiểm tra idempotency key: cùng payload/target trả cùng handoff; khác trả 409. Cặp outcome/connection đã có cũng trả handoff hiện hữu khi tương thích, không tạo lần thứ hai bằng key mới. Draft/Rejected/Summary/Decision/outdated không gửi được.
3. Snapshot title/body/due/remote assignee/project/type và correlation marker từ revision đã duyệt, không từ form client hoặc model URL. Ghi Handoff Pending + Outbox + HandoffRequested activity atomic. Publish queue chưa phải Succeeded.
4. Owner TeamTrace vẫn bắt buộc nhưng không suy remote assignee từ email/name. Mapping provider account ID phải đã được xác minh. Nếu project cho unassigned, UI nói rõ task ngoài sẽ unassigned và snapshot giữ lựa chọn đó; nếu project bắt buộc assignee mà chưa map được thì validation block trước gửi. Không thêm bảng identity sync chỉ để phục vụ một demo.

## 4. Worker, retry và Unknown

Reuse outbox dispatcher/lease foundation 2A; consumer handoff riêng theo messageType. Không tự áp retry analysis cho remote create vì side effect khác nhau.

| Tình huống | Chuyển trạng thái / hành vi |
| --- | --- |
| Pending đến hạn | Claim lease/token, kiểm tra lại requester active/quyền hiện tại, source/owner/connection/confirmed revision, commit Sending trước network call |
| Provider xác nhận có ID hợp lệ | Completion token/version hợp lệ → Succeeded + external ID/URL + completedAt + activity atomic |
| Chắc chắn không tạo, lỗi transient theo contract provider | Failed hoặc lịch retry bounded dùng cùng row/key/snapshot + outbox mới; recheck mọi điều kiện khi gửi lại |
| Chắc chắn bị từ chối, không transient | Failed + safe error/action hướng dẫn; không retry nóng |
| Timeout/reset/mất response sau khi request có thể đã đến provider | Unknown + activity; không blind retry create |
| Worker chết khi Sending hoặc mất lease sau network call | Recovery coi là Unknown, reconcile theo correlation/idempotency; không biến expiry thành Pending để tạo lại |
| Succeeded nhận duplicate message | No-op, không gọi provider lần nữa |

Provider hỗ trợ idempotency thì dùng stable key theo contract đã xác minh. Nếu không hỗ trợ, dùng correlation marker để tìm/đối soát; marker/search eventual consistency không tự bảo đảm exactly-once. HTTP 5xx không mặc định chứng minh chưa tạo. Phân loại rõ status/transport error theo tài liệu provider và tests. Backoff/max attempts chỉ áp lỗi chắc chắn an toàn để retry; đặt timeout/lease/heartbeat có giới hạn và fencing như 2A.

Không giữ DB transaction qua network. Recheck quyền ngay trước side effect, ghi thời điểm kiểm tra; vẫn có khe thời gian quyền thay đổi sau check mà provider đã nhận request. Báo giới hạn này trong runbook, không hứa thu hồi remote task. Reconcile vẫn có thể tìm ra task đã tạo từ nguồn nay outdated và lưu lịch sử; không được tạo task mới từ nguồn đó. Handoff thất bại không làm Task mất Confirmed.

## 5. UI, tests và nghiệm thu

Thêm vào UI thật 2C: chọn connection, preview snapshot + remote assignee/unassigned, yêu cầu gửi, trạng thái Pending/Sending/Succeeded/Failed/Unknown, external link đã xác minh, retry/reconcile khi được phép và timeline. Tách rõ “đã duyệt” với “đã bàn giao”; disable double-submit, giữ idempotency key khi mất response. Connection management tối thiểu cho Owner hoặc admin runbook; không phải hoàn thiện toàn bộ sample integrations/settings.

Tests bắt buộc:

- DB/API thật: role/CSRF/cross-workspace, Draft/Rejected/outdated/inactive owner/disabled connection bị chặn, payload immutable, key replay/conflict, unique outcome+connection, rollback atomic, migration 13→15.
- Race: hai request cùng task; import/deactivate member/revoke requester/disable connection trước send; check đúng lock order/version. Không giữ lock khi adapter đang chờ.
- Adapter contract: success ID/link, invalid response, auth/permission/validation failure, rate limit, ambiguous 5xx/reset/timeout, trusted-host validation, verified assignee/unassigned; không log credentials.
- Recovery: mất response sau fake provider đã lưu task, crash Sending/lease expiry, duplicate queue sau success, stale worker completion; kết quả Unknown/reconcile, số lần create không tăng vì blind retry.
- Browser: Confirmed task → gửi → xem external reference sau reload; Failed/Unknown hướng dẫn đúng, Member/Viewer không gửi. Mock failure injection trong fixture, không production route.
- Một demo provider thật trên project test được chỉ định: external ID/URL thực, kiểm tra task ngoài và history trong TeamTrace. Ghi provider/version/cấu hình không secret, kết quả và giới hạn; contract tests không thay thế bước này.

Done khi schema/API/worker/UI và test failure/recovery pass, có bằng chứng tích hợp thật và runbook cấu hình/đối soát. Nếu credentials/provider chưa có, đánh dấu phần này pending thay vì hoàn tất FR-09. Cập nhật status/context và bàn giao phase 5 bộ dữ liệu/demo IDs an toàn. Chỉ cân nhắc phase 4 khi core import→review→handoff đạt gate; không tự mở rộng provider thứ hai.
