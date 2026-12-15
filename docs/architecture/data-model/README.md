# TeamTrace — thiết kế dữ liệu và nghiệp vụ cho tiểu luận

Ngày lập: **02/11/2026**. Trạng thái: **thiết kế đã được người dùng xác nhận ngày 03/11/2026**.

Tài liệu dựa trên [phạm vi TeamTrace](../../../context.md), [quy tắc repository](../../../AGENTS.md), [đăng nhập hiện có](../authentication.md) và bản phân tích Fireflies.ai/Otter.ai do người dùng đính kèm (`Pasted text.txt`, ngày nghiên cứu 02/11/2026). Các công bố sản phẩm trong bản phân tích chưa được kiểm chứng lại trong lần thiết kế này. ERD dưới đây là thiết kế của TeamTrace, không phải schema nội bộ của hai sản phẩm đó.

Đọc theo thứ tự:

1. Tài liệu này: phạm vi, nghiệp vụ, giả định và tiêu chí nghiệm thu.
2. [ERD và từ điển dữ liệu](erd.md): bảng, quan hệ, khóa và ràng buộc.
3. [Class diagram và ánh xạ ORM](domain-and-orm.md): mô hình miền, transaction và hướng triển khai .NET.

## 1. Mục tiêu thiết kế

Đủ để chứng minh một luồng xuyên suốt: **nhập transcript → tạo đề xuất AI → kiểm chứng nguồn → sửa và duyệt → bàn giao công việc đã xác nhận → xem lại lịch sử**. Hệ thống hỗ trợ người quyết định; AI không tự xác lập cam kết chính thức.

Giữ một backend dạng modular monolith, API và worker như repository hiện tại; một PostgreSQL database. Workspace là ranh giới dữ liệu được đề xuất, không thêm một tầng Organization/Enterprise ở bản đầu. Không biến TeamTrace thành phần mềm quản lý dự án đầy đủ.

### Phạm vi theo giai đoạn

| Mức | Nội dung | Dữ liệu cần có |
| --- | --- | --- |
| Lõi bắt buộc | Tài khoản từ OIDC, thành viên workspace, nhập VTT, transcript bất biến theo phiên bản, AI draft, bằng chứng, sửa/duyệt và lịch sử | 12 bảng nghiệp vụ lõi và 1 bảng kỹ thuật outbox |
| Hoàn tất luồng FR-09 | Bàn giao task tới **một** đích được cấu hình; lưu kết quả, lỗi và chống gửi lặp trong phạm vi có thể bảo đảm | Thêm `integration_connection`, `task_handoff`: tổng 15 bảng |
| Thứ yếu FR-11 | Decision Ledger và quan hệ quyết định thay thế | Dùng `outcome.kind = Decision` và self-FK; không thêm một phân hệ lớn |
| Hoãn | Bot tham gia họp, audio/video, Whisper, voice profile, live transcription, calendar, custom template designer, chat/RAG, vector search, gửi email mời tự động, analytics, billing, task board, đồng bộ task hai chiều | Không tạo bảng trước cho các khả năng này |

Lõi vẫn dùng RabbitMQ theo định hướng repository. `outbox_message` là bảng kỹ thuật để không mất yêu cầu xử lý giữa DB và queue, không phải một chức năng sản phẩm mới. Một outbox dispatcher trong worker là đủ; không cần event sourcing, workflow engine hoặc microservices bổ sung.

### Baseline đã xác nhận và chi tiết còn mở

| Mã | Giả định thiết kế | Hệ quả / quyết định còn mở |
| --- | --- | --- |
| A1 | Một user có thể tham gia nhiều workspace; dữ liệu nghiệp vụ chỉ thuộc một workspace | Workspace là phạm vi tổ chức đã duyệt ở bản đầu |
| A2 | Một workspace có Owner, Manager, Member, Viewer | Ma trận dưới đây đã được duyệt; không suy quyền từ claim provider |
| A3 | Người chịu trách nhiệm của task chính thức là một thành viên đang hoạt động trong workspace | Chưa hỗ trợ giao cam kết chính thức cho khách ngoài hệ thống; draft vẫn giữ tên được AI trích xuất |
| A4 | Một loại đầu vào triển khai đầu tiên: VTT; chỉ xử lý sau khi nhập xong | Không bắt buộc audio/ASR hoặc kết quả trực tiếp. Giới hạn file, encoding và VTT subset cần chốt khi làm intake |
| A5 | Mỗi task có tối đa một owner và một hạn theo ngày, có thể chưa có hạn | Không làm nhiều assignee, recurrence hay project execution status |
| A6 | Summary cũng được duyệt như task/decision | Có thể hiển thị draft có nhãn rõ ràng; chỉ bản đã duyệt được gọi là official |
| A7 | Chỉ một đích handoff cho demo FR-09; Jira là ứng viên từ phạm vi hiện có | Chưa coi Jira là lựa chọn tích hợp đã phê duyệt. Chỉ mở rộng adapter khi thật sự cần |
| A8 | Sau Confirmed/Rejected không sửa nội dung trực tiếp | Sửa tiếp bằng đề xuất mới và liên kết lịch sử. Luồng sửa một task đã bàn giao chưa thuộc MVP |
| A9 | Chưa bật xóa transcript theo retention trong bản đầu | Archive ẩn khỏi luồng làm việc; purge dữ liệu và thời hạn lưu cần quyết định riêng |
| A10 | Người dùng xác nhận EF Core 8 + PostgreSQL | EF Core 8/Npgsql 8 và migration cho tám bảng intake đã được thêm; xem hướng dẫn phát triển |

## 2. Bài học từ sản phẩm hiện có và cách thu gọn

| Bằng chứng trong báo cáo đính kèm | Áp dụng cho TeamTrace | Không suy rộng thành |
| --- | --- | --- |
| Fireflies có `raw_text`, `text`, speaker và thời gian trong Sentence; Otter liên kết action item về transcript | Tách nguồn khỏi outcome; bằng chứng trỏ tới segment thuộc đúng phiên bản nguồn | Hai nhà cung cấp dùng cùng schema hoặc cùng ORM |
| Cả hai cho sửa nguồn rồi chủ động regenerate | Nguồn sửa tạo revision mới; tạo lại là analysis run mới, không ghi đè kết quả đã duyệt | Tự động cập nhật mọi task bên ngoài sau khi sửa transcript |
| Có thể có action item chưa gán; owner/deadline cần kiểm tra | Lưu nguyên văn tên/hạn AI đề xuất, tách khỏi member/date đã được người duyệt xác định | Tên speaker là user hoặc AI luôn trích xuất được deadline |
| Có nhiều trạng thái thu nhận và xử lý | Tách file không hợp lệ, đang xử lý, không có outcome, lỗi xử lý và thiếu cấu hình | Mọi trường hợp thiếu summary đều là lỗi AI |
| Xóa transcript có thể làm mất khả năng regenerate | Giữ revision nguồn đã được tham chiếu; không cascade xóa evidence/history | Phải sao chép chính sách retention/Trash của sản phẩm thương mại |
| Sản phẩm có nhiều capture path, template, chat và integration | Học cách tách trách nhiệm và truy nguyên | Phải làm lại toàn bộ bộ tính năng của Fireflies/Otter |

Nguồn tiêu biểu được dẫn trong báo cáo: [Fireflies Sentence](https://docs.fireflies.ai/schema/sentence), [Fireflies Summary](https://docs.fireflies.ai/schema/summary), [Otter Action Items](https://help.otter.ai/hc/en-us/articles/25983095114519-Action-Items-Overview), [Otter regenerate](https://help.otter.ai/hc/en-us/articles/25846455610263-Regenerate-the-summary), [Otter retention](https://help.otter.ai/hc/en-us/articles/19500988656279-Set-a-custom-Data-Retention-policy). Đây là căn cứ học hỏi hành vi, không chứng minh cơ chế lưu trữ hoặc chất lượng AI của họ.

## 3. Thuật ngữ và ranh giới

| Khái niệm | Nghĩa trong thiết kế |
| --- | --- |
| User | Tài khoản nội bộ, được ánh xạ từ cặp issuer + subject của OIDC. Email chỉ là thông tin hiển thị |
| WorkspaceMember | Quan hệ user–workspace, chứa role và trạng thái hoạt động; không đồng nghĩa người tham dự họp |
| Meeting | Hồ sơ cuộc họp, ngày giờ/ngữ cảnh và quyền truy cập theo workspace |
| TranscriptRevision | Một ảnh chụp nguồn hoàn chỉnh, bất biến; gồm raw source và các segment theo thứ tự |
| Speaker label | Nhãn người nói trong nguồn, có thể không biết hoặc không phải user; không có FK ngầm tới tài khoản |
| AnalysisRun | Một lần yêu cầu AI xử lý một transcript revision với model/prompt/schema version cụ thể |
| Outcome | Một đề xuất có loại Summary, Task hoặc Decision, có vòng đời duyệt riêng |
| OutcomeRevision | Ảnh chụp nội dung của outcome ở mỗi lần sửa draft; phiên bản được xác nhận phải xác định được chính xác |
| Evidence | Liên kết revision của outcome với một hay nhiều segment nguồn; không chỉ là chuỗi quote rời rạc |
| Commitment | Task đã xác nhận và có owner chịu trách nhiệm; là cách nhìn nghiệp vụ, không cần bảng thứ hai |
| TaskHandoff | Một ý định bàn giao một task revision đã duyệt tới một connection; trạng thái gửi độc lập trạng thái duyệt |
| ActivityEvent | Lịch sử nghiệp vụ append-only: ai làm gì, lúc nào, với đối tượng/phiên bản nào; khác request log |

## 4. Luồng nghiệp vụ và bất biến

```mermaid
flowchart LR
    A[Nhập VTT hợp lệ] --> B[Lưu revision nguồn]
    B --> C[Analysis run qua queue]
    C --> D[Draft và evidence]
    D --> E[Người có quyền kiểm tra]
    E --> F[Sửa draft: thêm revision]
    F --> E
    E --> G[Confirmed]
    E --> H[Rejected]
    G --> I[Task có owner và nguồn còn phù hợp]
    I --> J[Handoff tới một đích]
    J --> K[Lưu external reference hoặc trạng thái lỗi]
```

### UC-01 — Đăng nhập và vào workspace

OIDC hiện có xác minh danh tính bên ngoài. Lần đầu ánh xạ thành `app_user` + `external_identity`, không tự tạo membership từ email/domain/provider group. Cặp issuer + subject duy nhất; không tự gộp hai tài khoản Microsoft/Google cùng email. Bản đầu chỉ cần một identity cho một user; schema cho phép nhiều identity nhưng luồng account linking hoãn.

Người chưa có membership chỉ được xem khu vực tài khoản. Membership ban đầu có thể được seed/quản trị trong demo; chưa cần invitations/email hoặc tự động cấp quyền từ IdP. API luôn kiểm tra user còn active, workspace chưa archive, membership còn active và quyền của thao tác.

### UC-02 — Tạo hồ sơ và nhập nguồn (FR-01–FR-02)

Người có quyền tạo meeting, nhập VTT. Xác thực định dạng, giới hạn và nội dung trước khi công bố nguồn sẵn sàng. Lưu nguyên văn file và các cue đã parse trong cùng transaction; không giữ một revision nửa hoàn chỉnh cho worker đọc.

Mỗi lần chỉnh transcript hoặc speaker label tạo **toàn bộ revision mới**. Cách sao chép snapshot đơn giản hơn một hệ thống diff ở mức tiểu luận. Các outcome cũ vẫn trỏ nguồn cũ. Không coi upload file giống nhau là cùng cuộc họp; hash dùng kiểm tra toàn vẹn, không đặt unique toàn hệ thống.

### UC-03 — Yêu cầu và hoàn tất phân tích (FR-03–FR-04)

Resolve model/prompt/schema đã cấu hình trước khi nhận yêu cầu. Nếu chưa có cấu hình AI, trả `ConfigurationUnavailable` và không tạo run với model giả hoặc không xác định. Khi đủ cấu hình, tạo `analysis_run(Queued)` + outbox cùng transaction. Worker xử lý đúng `transcript_revision_id`, không lấy bản mới nhất khi đang chạy. Nếu cấu hình không còn khả dụng lúc thực thi, run Failed với mã lỗi rõ ràng; không tự gọi AI bên ngoài.

Output phải hợp lệ theo schema, tham chiếu đúng segment và không tự gán membership. Lưu outcomes/revision đầu/evidence cùng lúc với `Succeeded` và activity; nếu lỗi parse/schema không ghi một phần rồi báo thành công. Run thành công có thể tạo **0 task/decision**; lưu số lượng và kết quả rỗng rõ ràng, không tạo task giả.

Một run thất bại có thể retry có giới hạn. Retry dùng cùng run; yêu cầu regenerate có chủ ý tạo run mới. Không xóa outcomes/history của run trước. UI nhóm kết quả theo run, mặc định mở run thành công gần nhất của nguồn hiện hành và luôn giữ lối xem run cũ; không lấy task từ nhiều run rồi gọi đó là một bản kết quả duy nhất.

### UC-04 — Xem nguồn, sửa, xác nhận hoặc từ chối (FR-05–FR-08)

- Correction chỉ áp dụng cho Draft. Append `outcome_revision`, evidence mới và activity trong một transaction; không sửa revision cũ.
- Mỗi outcome AI phải có ít nhất một segment hỗ trợ phần nội dung trước khi công bố draft để review. Owner/deadline có thể thiếu evidence và phải để chưa xác định; model không được bịa segment ID để vượt kiểm tra.
- Người duyệt sửa tên AI đề xuất thành `owner_member_id` khi đủ căn cứ. Không gán owner bằng so khớp tên đơn thuần; deadline tương đối chỉ chuyển thành ngày khi ngày họp, múi giờ và ý nghĩa đủ rõ.
- Confirm kiểm tra: quyền hiện tại, đúng revision mới nhất, ít nhất một evidence hợp lệ, nguồn còn hiện hành, nội dung hợp lệ; Task còn cần một owner đang active. Deadline không bắt buộc. Summary/Decision không có owner/deadline kiểu task.
- Confirm/Reject ghi activity trỏ đúng revision. Rejected cần lý do. Confirmed/Rejected là trạng thái kết thúc của đề xuất đó.
- Client gửi phiên bản nó đang xem. Nếu người khác đã sửa/duyệt, trả conflict để tải lại; không ghi đè hoặc xác nhận âm thầm một nội dung mới.

### UC-05 — Nguồn thay đổi và tạo lại

Run đang xử lý nguồn cũ vẫn có thể hoàn tất, nhưng được đánh dấu **outdated** theo so sánh với revision nguồn hiện hành. Không có cờ `is_stale` chỉnh tay: trạng thái này được suy ra từ ID/sequence của nguồn.

Draft nguồn cũ không được Confirm. Phải phân tích lại nguồn hiện hành và review draft mới. Outcome đã Confirmed vẫn là bản ghi lịch sử đã được duyệt từ nguồn cũ; không tự thu hồi sự xác nhận đó và không tự thay nội dung bằng AI mới. UI hiển thị rõ nguồn đã có bản mới. Theo phương án bảo thủ cho MVP, chặn **handoff mới** từ nguồn outdated; handoff đã thành công vẫn giữ nguyên lịch sử.

Không gộp tự động outcome từ nhiều lần regenerate: có thể sinh đề xuất tương tự, người duyệt vẫn cần xem nguồn. Khi xác nhận task có dấu hiệu trùng cam kết đã tồn tại, ứng dụng cảnh báo để người duyệt quyết định; không dùng độ tương tự để tự hợp nhất hoặc tự duyệt. Chống bản tin queue trùng là một vấn đề kỹ thuật riêng, không bảo đảm chống mọi trùng lặp về nghĩa.

### UC-06 — Bàn giao task đã duyệt (FR-09)

Chỉ Task Confirmed, đúng revision đã duyệt, owner còn active, nguồn chưa outdated và connection còn dùng được mới tạo `task_handoff`. Lưu payload snapshot, khóa chống lặp và outbox cùng transaction. Worker kiểm tra lại quyền của người yêu cầu và các điều kiện này ngay trước khi thực hiện side effect; quyền trên provider được kiểm tra qua phản hồi API.

Provider nhận task; chỉ khi nhận xác nhận hợp lệ mới ghi `Succeeded`, external ID/URL và activity. Không coi việc publish queue là bàn giao thành công. Lưu Jira account ID nếu đã xác minh/mapping rõ ràng; không giả định email hoặc tên trong TeamTrace chính là assignee bên Jira. Nếu chưa map được có thể để task bên ngoài unassigned khi provider/project cho phép, nhưng phải báo rõ; nếu không cho phép thì dừng yêu cầu và bổ sung mapping.

Timeout sau khi provider có thể đã tạo task đưa handoff về `Unknown`, không tự tạo tiếp một task mới. Nếu provider có idempotency key thì dùng nó; nếu không, gắn correlation marker và đối soát hoặc yêu cầu kiểm tra thủ công. Không cam kết exactly-once xuyên DB–RabbitMQ–Jira. Task vẫn Confirmed khi handoff lỗi; hai trạng thái phục vụ hai nghiệp vụ khác nhau.

### UC-07 — Lịch sử và quyết định (FR-10–FR-11)

Timeline lấy từ activity, kèm tham chiếu revision/evidence/run/handoff. Correction không mất nội dung trước đó. Activity ghi actor, thời điểm UTC, loại thao tác và đối tượng, không lưu token hoặc toàn bộ transcript trong log.

Decision Ledger là bộ lọc outcome `Decision + Confirmed`. Khi quyết định B thay A: B phải được duyệt; A và B cùng workspace; cả hai là Decision; A đang có hiệu lực. Giữ A, nội dung, evidence và lịch sử của A. `B.supersedes_outcome_id = A.id`; A được hiển thị “đã thay thế bởi B” qua truy vấn ngược. Chuỗi A ← B ← C hợp lệ; A ← B và A ← C cùng hiệu lực bị chặn. Không dùng similarity/RAG để tự tuyên bố hai quyết định xung đột hoặc thay thế nhau.

### UC-08 — Archive và lưu giữ

Archive meeting/workspace làm ngừng tạo phân tích, sửa/duyệt/handoff mới; lịch sử vẫn đọc được nếu còn quyền. Bản đầu không cho hard-delete nguồn có tham chiếu. `RESTRICT` giúp tránh xóa dây chuyền, không thay thế chính sách bảo vệ dữ liệu: purge có chủ đích cần quy trình và quyết định retention riêng, kể cả backup. Không quảng bá archive là đã xóa dữ liệu.

## 5. Ma trận quyền đã xác nhận

Đây là **phương án A2 đã được xác nhận**; các API workspace/intake thực thi các quyền tương ứng. Giới hạn một workspace; chưa có private meeting hay chia sẻ bằng public link. Ai cần bảo mật theo từng meeting phải dùng workspace riêng trong MVP hoặc thiết kế ACL sau.

| Thao tác | Owner | Manager | Member | Viewer |
| --- | --- | --- | --- | --- |
| Đọc meeting, transcript, outcome, history trong workspace | Có | Có | Có | Có |
| Tạo meeting, nhập/sửa transcript, yêu cầu analysis | Có | Có | Có | Không |
| Sửa draft, bổ sung evidence | Có | Có | Có | Không |
| Confirm/Reject, supersede Decision | Có | Có | Không | Không |
| Yêu cầu handoff Task đã Confirmed | Có | Có | Không | Không |
| Archive meeting | Có | Có | Không | Không |
| Quản trị member/role, connection và archive workspace | Có | Không | Không | Không |

Bổ sung 2026-12-14 (người dùng chọn, trước đây thuộc mục Hoãn): Owner mời người qua link dùng một lần (`workspace_invitation`: chỉ lưu SHA-256 của token, hết hạn 7 ngày, có thể thu hồi, vai trò Manager/Member/Viewer; không tạo Owner qua link) và quản lý role/trạng thái thành viên trên trang Members. Link là thông tin xác thực; email claim của provider không được coi là đã xác minh, chỉ dùng để từ chối khi rõ ràng là tài khoản khác. TeamTrace không tự gửi email. Chuông thông báo đọc từ `activity_event` trong các workspace đang active của người dùng; `notification_state` chỉ lưu thời điểm đã xem. Thông báo không cấp quyền cho thao tác nào.

Không cho vô hiệu hóa/hạ quyền Owner active cuối cùng. Việc tạo workspace và gán Owner đầu tiên phải atomic. Member bị vô hiệu hóa vẫn được giữ trong dữ liệu lịch sử. Nếu owner của task không còn active, giữ trách nhiệm đã ghi nhận nhưng báo “cần xem lại người phụ trách”; chặn handoff mới, không âm thầm chuyển owner sang người khác.

Để giữ scope nhỏ, chưa có phân tách người sửa và người duyệt bắt buộc: Owner/Manager có thể tự duyệt draft mình sửa. Nếu tiểu luận yêu cầu four-eyes approval, cần thay policy và tiêu chí nghiệm thu; không thêm trước một workflow phê duyệt nhiều cấp.

## 6. Trạng thái độc lập

| Đối tượng | Trạng thái lưu | Quy tắc |
| --- | --- | --- |
| Meeting / Workspace | `archived_at` nullable | Không gộp “Archived” với lỗi phân tích |
| TranscriptRevision | Snapshot hoàn chỉnh đã commit | File lỗi bị từ chối trước khi công bố revision, không giả vờ có transcript |
| AnalysisRun | `Queued → Running → Succeeded / Failed` | Failed có error code an toàn; retry hợp lệ trở về Queued; stale là thuộc tính suy ra |
| Outcome | `Draft → Confirmed / Rejected` | Correction tạo revision khi vẫn Draft, không đổi review state |
| Decision hiệu lực | Suy ra từ Confirmed và không bị một Decision Confirmed khác thay thế | Không thêm `Superseded` vào ReviewStatus |
| TaskHandoff | `Pending → Sending → Succeeded / Failed / Unknown` | Chỉ lỗi chắc chắn chưa tạo task mới được retry; Unknown phải đối soát |
| OutboxMessage | `Pending → Processing → Published` hoặc `Dead` | Có lease/retry; Published không đồng nghĩa nghiệp vụ consumer đã hoàn tất |

Task Confirmed là cam kết đã duyệt, không có nghĩa đang Doing hoặc Done. Trạng thái thực thi thuộc hệ thống đích và chưa đồng bộ về TeamTrace trong bản đầu.

## 7. Liên kết yêu cầu và nghiệm thu

| Yêu cầu | Mô hình phục vụ | Kịch bản chứng minh |
| --- | --- | --- |
| FR-01–02 | Meeting, TranscriptRevision, TranscriptSegment | Import VTT hợp lệ; lỗi định dạng không tạo revision nửa vời; nhập tay không phụ thuộc integration |
| FR-03–04 | AnalysisRun, Outcome, OutcomeRevision, OutboxMessage | Tạo run bất đồng bộ, model được cấu hình; output rỗng phân biệt lỗi; bản tin lặp không sinh hai bộ outcome |
| FR-05–06 | OutcomeEvidence, TranscriptSegment | Lọc task theo owner/review/deadline; bấm evidence mở đúng revision, speaker và thời gian |
| FR-07–08 | Outcome, OutcomeRevision, ActivityEvent, WorkspaceMember | Viewer không sửa/duyệt; Member không Confirm theo A2; sửa tạo revision; Draft/Rejected không handoff |
| FR-09 | IntegrationConnection, TaskHandoff, OutboxMessage | Chỉ task hợp lệ được gửi; lưu external ID thật; timeout chưa chắc kết quả không tự tạo task lần nữa |
| FR-10 | ActivityEvent và immutable revisions | Nhìn lại được ai đề xuất/sửa/duyệt, chính xác nội dung và nguồn lúc đó |
| FR-11 thứ yếu | Outcome self-reference | B thay A giữ A; ngăn thay thế chéo workspace và hai bản cùng thay A |

Các trường hợp biên phải có khi triển khai, chưa phải test đã chạy:

1. Hai tài khoản cùng email khác issuer/subject không tự được gộp hoặc cấp quyền.
2. Cố gán task owner/evidence/integration từ workspace khác bị chặn bởi cả application và FK phù hợp.
3. AI chỉ biết “anh Khang” hoặc “thứ Sáu”: giữ nguyên văn; không giả ID/ngày; task chưa có owner không Confirm.
4. Transcript thay đổi trong lúc model đang chạy: kết quả vẫn về nguồn cũ và bị đánh dấu outdated.
5. Hai reviewer mở revision 2: một người sửa thành revision 3; người kia Confirm revision 2 nhận conflict.
6. Correction và review event không commit nếu bất kỳ phần nào của transaction lỗi.
7. Worker nhận lại cùng run/message sau restart không tạo outcome trùng; outbox đã publish nhưng chưa mark vẫn an toàn khi phát lại.
8. Provider đã tạo task nhưng mất response: handoff Unknown; retry không tạo task mới khi chưa đối soát.
9. Archive không xóa transcript/evidence/history và chặn side effect mới.
10. Confirmed task/decision không bị một lần regenerate ghi đè; Decision thay thế vẫn truy về nguồn cũ.

## 8. Lộ trình triển khai vừa sức

1. **Identity + workspace + intake:** internal user mapping, membership/authorization, meeting, nhập VTT và snapshot. Dùng một workspace demo, không cần invitation UI.
2. **Phân tích + review:** schema output AI tối thiểu, analysis run/outbox, outcome/evidence, correction, confirm/reject, timeline; kiểm thử bằng transcript tổng hợp/anonymized.
3. **Một handoff end-to-end:** chọn đích thực tế có thể cấp quyền; thêm connection/handoff, xử lý lỗi và tình huống Unknown. Adapter giả chỉ chứng minh contract, chưa hoàn tất tích hợp thật FR-09.
4. **Decision Ledger nếu còn thời gian:** bật loại Decision và self-reference đã dự phòng. Không làm RAG/conflict engine.

A1–A3, A6, A8 và ORM đã được người dùng xác nhận ngày 03/11/2026. Các bước còn lại có thể phát triển dần; không cần làm xong toàn bộ UI demo hiện có để chứng minh luồng nghiệp vụ chính.

Trạng thái triển khai hiện tại: xem [hướng dẫn phát triển intake](intake-development.md). 13 bảng intake/analysis/outcome/outbox đã có migration; backend review/history/filter đã triển khai theo [contract 2B](../outcome-review-contract.md). UI review đã nối theo [phase 2C](../../ui/persisted-review.md); handoff còn ở giai đoạn sau và model thật chưa được kiểm chứng.

Kế hoạch thực hiện từng phần tiếp theo, context cho agent, nhánh/PR và tiêu chí nghiệm thu nằm tại [docs/implementation](../../implementation/README.md). Kế hoạch giữ thứ tự nghiệp vụ trên, tách bước 2 thành analysis backend, review backend và UI thật; Decision Ledger vẫn thứ yếu.
