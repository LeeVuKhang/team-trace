# Phase 2C — Nối UI thật cho analysis, evidence và review

Trạng thái mới (03/11/2026): **UI persisted đã triển khai và kiểm chứng với API/DB/broker/production worker thật, synthetic OIDC/model** trên `feat/persisted-review-ui`; xem [routes/runbook và bàn giao phase 3](../ui/persisted-review.md). Model thật/provider consent chưa kiểm chứng. Implementation `1107fc9`: 100 frontend tests, 156 backend tests, production build và browser acceptance qua API/DB/broker/worker thật đạt; không skip. Nội dung dưới giữ kế hoạch để đối chiếu. Đọc [context chung](README.md), contract thực tế của [2A](phase-2a-analysis.md) và [2B](phase-2b-review.md). Nhánh `feat/persisted-review-ui` từ main đã có hai API. Hoàn tất phần tương tác FR-03–08/10; chưa nút gửi provider thật hoặc ledger.

## Hiện trạng phải giữ đúng

`features/intake/` dùng cookie API thật tại `/app/workspaces`; workspace/meeting/revision selection hiện nằm trong bộ nhớ. `/workspaces` và `/w/:workspaceId` có màn review/handoff nhưng dùng sample data. Chỉ tái sử dụng presentation components/styles nếu phù hợp, không lấy sample service/session storage làm dữ liệu, quyền hoặc fallback cho meeting thật. `core/auth` giữ phiên đăng nhập thật; `accountReturnUrl` hiện giới hạn `/app/workspaces` và một số route tài khoản.

## 1. Routes, navigation và API client

1. Giữ entry `/app/workspaces` và intake đã có. Đề xuất thêm lazy routes dưới `/app/workspaces/:workspaceId/meetings/:meetingId` cho detail/analysis, `/runs/:runId` cho kết quả, `/outcomes/:outcomeId` cho review/history. Cố định URL/run/source đang xem để reload/deep link tái lập đúng dữ liệu; không dùng sample route `/w/...` cho dữ liệu thật.
2. Guard chỉ xác minh session; backend vẫn quyết định workspace permission. Mở rộng allowlist return URL ở frontend và kiểm tra backend auth return URL policy nếu cần. Chỉ nhận route nội bộ hợp lệ; từ chối external URL, protocol-relative, encoded redirect lách allowlist. Tests phải bao gồm sign-in trở về route sâu hợp lệ và URL tấn công.
3. Tạo feature API clients/DTO từ contract thật, giữ cookie credentials và CSRF token qua pattern `features/intake/intake-api.ts`. Mutation gửi expected versions/exact revision; không phân tích nội dung `title` lỗi để đoán code, dùng ProblemDetails code mới. Không thay đổi toàn bộ serializer/enum intake; map enum số/string ở đúng boundary.
4. Hủy requests/polling khi đổi workspace/meeting/run hoặc destroy component; response cũ không được ghi đè state mới. Không ghi transcript/draft vào localStorage để giả persistence. Có loading/empty/denied/unavailable/error rõ ràng, retry do người dùng hoặc polling có kiểm soát; không hiện sample outcomes khi API lỗi.

## 2. Luồng phân tích và xem kết quả

- Meeting chưa có nguồn: dẫn tới import VTT. Có nguồn: hiện revision, ngày họp/múi giờ và action yêu cầu phân tích cho role hợp lệ. Thiếu AI config hiện unavailable, không spinner vô hạn hay tự gọi dịch vụ khác.
- Mỗi click có chủ đích tạo requestKey mới; retry sau lỗi network giữ key và input để backend trả run đã nhận. Double-click bị chặn trong lúc gửi. Regenerate là action rõ ràng tạo run mới; nói rõ kết quả đã duyệt vẫn được giữ.
- Hiện Queued/Running/Succeeded/Failed và safe error/retry state; status async không mang nghĩa Confirmed. GET polling hữu hạn/backoff, dừng khi terminal/tab không cần/route rời đi; có Refresh. Đề xuất polling trước để hoàn tất luồng. SignalR chỉ bổ sung khi có workspace group authorization, revalidation khi quyền đổi và reconnect; hub RequireAuthorization hiện tại chưa đủ để broadcast dữ liệu workspace.
- Mặc định chọn run Succeeded mới nhất của nguồn hiện hành; nếu chưa có, hiện các run đang chạy/lỗi hoặc chưa phân tích. Cho phép chọn run cũ với nhãn nguồn/outdated; không gộp các run thành một kết quả. Phân biệt success 0 tasks/decisions với failure. Manual additions hiển thị riêng theo source.
- Lọc task bằng server theo owner/review/due, có no-owner/no-due rõ ràng và pagination; không lọc chỉ trên trang đầu rồi báo toàn bộ. UI phân biệt owner AI nguyên văn với member đã gán, due suggestion với ngày đã duyệt.

## 3. Evidence, correction và review

1. Outcome detail hiển thị kind/status/run/source/revision, title/body và raw suggestions. Evidence bấm mở exact segment của exact source revision, speaker/timestamp nếu có; nếu revision >200 segments thì vẫn lấy đúng ID. Render text an toàn, không dùng HTML model/transcript chưa sanitize. Không tạo quote giả khi không có evidence.
2. Draft edit gồm title/body, chọn member active trong workspace, date nullable, Content evidence, reason. Member picker paginate/search dữ liệu thật, không chỉ 50 dòng đầu và không tự gán từ tên speaker. Owner/DueDate evidence riêng khi có; thay đổi do người dùng bổ sung được diễn đạt đúng nguồn quyết định.
3. Gửi correction với version/revision đang xem; response cập nhật snapshot mới. 409 giữ bản nháp nhập của người dùng để đối chiếu, tải state mới có chủ ý; không tự replay sửa/Confirm lên revision mới. 401/403/404 dừng mutation và cập nhật session/quyền; không rò nội dung cũ sau khi đổi workspace/logout.
4. Owner/Manager được Confirm/Reject; Member chỉ edit, Viewer chỉ đọc. UI permitted actions hỗ trợ trải nghiệm, không thay backend checks. Confirm preview nêu exact revision/evidence/owner/due, cảnh báo possible duplicate và outdated. Không ép điền due date; Task chưa có owner chưa cho Confirm. Reject cần reason.
5. Confirmed/Rejected read-only, hiển thị người/thời điểm duyệt và exact snapshot. Không có “sửa trực tiếp” hoặc “undo confirm”. Bổ sung thiếu sót bằng manual draft mới theo API 2B, có nguồn/evidence; không tạo task ngoài meeting. Outcome outdated báo rõ vì nguồn có bản mới, giữ lịch sử nhưng chặn Confirm/handoff mới.
6. Timeline có pagination và liên kết exact revision/source, cho xem trước/sau correction. Khi xem history, luôn ghi đang xem revision nào; không dùng form latest làm nội dung lịch sử. Archive cho đọc, chặn controls ghi.

## 4. Kiểm thử và tiêu chí bàn giao

| Lớp | Các ca cần kiểm tra |
| --- | --- |
| Unit/HTTP client | CSRF + credentials + versions, requestKey retry, enum/error mapping, cursor/filter, 401/403/404/409/503, hủy response cũ, polling dừng/tiếp tục |
| Routing/component | Guard/returnUrl an toàn, reload deep link đúng run/outcome, role controls, success-empty khác Failed, old source warning, safe text rendering, conflict không tự Confirm |
| Browser + API/DB thật | Login synthetic → chọn workspace → tạo meeting/import → request run → worker synthetic model tạo draft → mở evidence → sửa/gán owner → Confirm/Reject → reload → history vẫn đúng |
| Isolation/concurrency | Workspace khác không đọc được, permission đổi giữa mở và submit, hai tab cùng sửa/duyệt, import nguồn mới lúc review, evidence sau segment 200, member sau trang đầu |
| UI | 320/768/1440px, keyboard/focus/dialog labels, loading/error/retry, không overflow mất nút, runtime console errors; không coi đây là chứng nhận accessibility đầy đủ |

Mở rộng hoặc thêm harness dựa trên `scripts/IntakeBrowserHarness` và Playwright helper hiện có. Các seam seed/fault/model synthetic chỉ ở test harness/DI fixture, không thêm test-auth endpoint vào app production. Browser test ít nhất một luồng phải đi qua API + PostgreSQL và worker, không chỉ mock mọi HTTP response. Kiểm chứng model thật được ghi riêng ở 2A/5; synthetic sign-in không chứng minh Microsoft/Google consent thật.

Chạy frontend unit/build/format file sửa, backend checks nếu đổi API/harness, browser checks trên production build; cập nhật runbook routes/commands và context. Done khi dùng UI thật hoàn tất import → analysis → evidence → correction → review → history, vẫn đọc đúng sau reload, và toàn bộ state lỗi/quyền/source/version được xử lý. Bàn giao phase 3 task Confirmed fixture, route/detail contract và chỗ gắn handoff; không hiển thị nút “gửi thành công” từ clipboard/sample state.
