# Kế hoạch triển khai các phase còn lại

Mốc đối chiếu: `main` tại `baefa33` ngày 03/11/2026, merge PR [#5](https://github.com/LeeVuKhang/team-trace/pull/5), chứa implementation `65d5798`. Đây là **kế hoạch**, không phải báo cáo các chức năng đã hoàn thành. Agent phải kiểm tra lại HEAD và mã hiện tại trước khi làm; nếu phase đã được triển khai sau mốc này thì tiếp nối phần thiếu, không áp lại thay đổi cũ.

## 1. Đọc gì và giữ ý định nào

Đọc theo thứ tự: [AGENTS.md](../../AGENTS.md) → [context.md](../../context.md) → [nghiệp vụ và quyền đã duyệt](../architecture/data-model/README.md) → [ERD](../architecture/data-model/erd.md) → [class/ORM/transaction](../architecture/data-model/domain-and-orm.md) → tài liệu này → file phase đang thực hiện. [Runbook intake](../architecture/data-model/intake-development.md) là hướng dẫn chạy phần đã có.

Các file này cùng mã nguồn đủ làm context; không cần lịch sử chat hoặc bản phân tích sản phẩm đính kèm. Bài học đã chốt từ nghiên cứu là tách nguồn khỏi kết quả suy diễn, giữ phiên bản/evidence, con người duyệt trách nhiệm và giữ lịch sử khi tạo lại. Không suy schema hay thuật toán nội bộ của Fireflies/Otter.

- Chỉ dẫn mới của người dùng quyết định phạm vi công việc. Baseline nghiệp vụ đã duyệt là mục tiêu; mã nguồn xác lập hiện trạng, không tự sửa mục tiêu chỉ vì code còn thiếu.
- Contract API, tên nhánh, cách chia PR, schema output v1 và các mặc định vận hành dưới đây là **đề xuất triển khai**. Agent có thể tinh chỉnh chi tiết kỹ thuật, cập nhật tài liệu/test đồng bộ, miễn giữ các bất biến đã duyệt. Không tự chọn model AI hoặc nhà cung cấp handoff còn chưa chốt.
- Nếu tài liệu cũ mâu thuẫn, xác định đoạn và lý do, sửa nhỏ nhất rồi ghi vào PR. Không dùng việc sửa hướng dẫn làm lý do tái cấu trúc rộng hoặc thêm nghiệp vụ.
- `docs/architecture/data-model/implementation-plan.md`, nếu còn trong máy, là kế hoạch local của đợt intake trước, có các mô tả trước khi PR #5 được triển khai. File này không cần cho context các phase còn lại và không nằm trong bộ tài liệu bàn giao; hiện trạng, quyết định và cách tiếp nối cần thiết đã được ghi trong `docs/implementation/` cùng runbook intake. Nếu sử dụng lại để tham khảo lịch sử, phải phân biệt rõ nội dung cũ với trạng thái đã merge.

Cập nhật phase 2A (03/11/2026): bản đồ phần dưới giữ mốc intake để giải thích điểm xuất phát. Pipeline analysis hiện đã có API/run/outbox/worker/RabbitMQ/Ollama adapter và output draft/evidence; xem [contract thực tế](../architecture/analysis-contract.md) và [runbook](../architecture/analysis-development.md). `ITranscriptProcessingPublisher.EnqueueAsync(meetingId)` đã được thay bằng envelope cố định run/source qua `IAnalysisBroker`. Gate model thật chưa đóng; 2B đã bổ sung backend review/history/filter theo [contract thực tế](../architecture/outcome-review-contract.md); UI 2C đã nối pipeline theo [runbook](../ui/persisted-review.md); handoff vẫn chưa triển khai.

## 2. Mốc đã hoàn thành và bản đồ mã nguồn

Phase 1 của lộ trình gốc đã merge: OIDC → internal user, membership, workspace/meeting, VTT bất biến, activity người dùng, API có phân quyền/CSRF và UI thật `/app/workspaces`. Có 8 bảng: `app_user`, `external_identity`, `workspace`, `workspace_member`, `meeting`, `transcript_revision`, `transcript_segment`, `activity_event`. Migrations hiện tại: `20261103033715_AddWorkspaceAndTranscriptIntake`, `20261103034125_HardenIntakeVersions`.

| Vị trí tương đối từ repo root | Hiện trạng / cách tiếp nối |
| --- | --- |
| `src/backend/TeamTrace.Domain/Intake/` | Entity intake, version, role/status; giữ ID và dữ liệu đã có |
| `src/backend/TeamTrace.Domain/Outcomes/Outcome.cs` | 2B đã thay scaffold `ReviewableOutcome` bằng policy review thực tế; Confirmed vẫn chưa cấp quyền handoff |
| `src/backend/TeamTrace.Application/Intake/Contracts.cs`, `VttParser.cs` | Port intake và parser; chưa có use case analysis/review hoặc port authorization dùng chung |
| `src/backend/TeamTrace.Infrastructure/Intake/IntakeService.cs` | Persistence lẫn orchestration intake; authorization đang private, mutations khóa workspace. Tách phần cần dùng chung có regression test, không mặc định đã có clean use case layer đầy đủ |
| `src/backend/TeamTrace.Infrastructure/Persistence/TeamTraceDbContext.cs`, `Migrations/` | Mapping 8 bảng và snapshot; thêm migration nối tiếp, không reset hai migration đã merge |
| `src/backend/TeamTrace.Api/Endpoints/IntakeEndpoints.cs` | Scope/filter/CSRF, ProblemDetails, readiness; endpoint mới cần cùng bảo vệ |
| `src/backend/TeamTrace.Api/Authentication/` | Cookie OIDC + internal user; không suy role từ identity provider |
| `src/backend/TeamTrace.Application/Abstractions/Messaging/ITranscriptProcessingPublisher.cs` | Chỉ `EnqueueAsync(meetingId)`; phải đổi contract sang run + nguồn cố định |
| `src/backend/TeamTrace.Infrastructure/Messaging/RabbitMq/`, `Ai/Ollama/` | Options, chưa có pipeline hay inference thật |
| `src/backend/TeamTrace.Worker/TranscriptProcessingWorker.cs` | Vòng chờ, chưa consume queue |
| `src/backend/TeamTrace.Application/Abstractions/Integrations/ITaskDestinationAdapter.cs` | Chỉ tên provider, chưa có create/reconcile contract |
| `src/frontend/src/app/features/intake/` | UI/API thật; selection trong bộ nhớ, chưa có route sâu tới review |
| `src/frontend/src/app/core/auth/`, `app.routes.ts` | Session guard; `accountReturnUrl` chỉ nhận một số route tài khoản và `/app/workspaces` |
| `/workspaces`, `/w/:workspaceId` trong UI | Các màn hình mẫu; không dùng sample store làm nguồn dữ liệu/quyền cho nghiệp vụ thật |
| `tests/backend/TeamTrace.Api.IntegrationTests/IntakeTests.cs`, `.github/workflows/ci.yml` | PostgreSQL thật, synthetic OIDC; test DB bắt buộc |
| `scripts/IntakeBrowserHarness/`, `scripts/verify-intake-ui.cjs` | Harness test-only, API/DB thật, synthetic sign-in; không phải auth bypass để deploy |

`/health` là liveness; `/health/ready` hiện chỉ kiểm tra DB và migrations. Có options RabbitMQ/Ollama hoặc hub SignalR không có nghĩa là đã có kết nối/consumer/notification. Foundation/auth-only vẫn chạy khi không cấu hình persistence; API dữ liệu cần DB. Không đổi chế độ này ngoài phạm vi cần thiết.

Intake đã có endpoint archive meeting và kiểm tra `workspace.archived_at`, nhưng chưa có endpoint/UI archive workspace. Ma trận quyền Owner cho archive workspace vẫn là policy đã duyệt; không mô tả nó như chức năng đã dùng được. Các phase mới phải tôn trọng trạng thái archive, không cần mở thêm màn quản trị workspace để chứng minh luồng core.

## 3. Thứ tự và ranh giới các phase

Giữ nguyên bốn bước nghiệp vụ trong thiết kế. Bước 2 được tách 2A/2B/2C để agent triển khai và kiểm tra từng phần; phase 5 là đóng gói nghiệm thu, không mở rộng sản phẩm.

| Thứ tự | Kế hoạch | Nhánh gợi ý | Phụ thuộc / điểm kết thúc |
| --- | --- | --- | --- |
| Đã merge | 1 — Identity, workspace, intake | PR #5 | 8 bảng + UI nhập VTT |
| 1 | [2A — Analysis và worker](phase-2a-analysis.md) | `feat/analysis-pipeline` | Dựa trên intake; 13 bảng, run/outbox/output draft bền vững |
| 2 | [2B — Review và lịch sử](phase-2b-review.md) | `feat/outcome-review` | Schema/output 2A; sửa/duyệt đúng revision, phân quyền, timeline |
| 3 | [2C — UI review thật](phase-2c-review-ui.md) | `feat/persisted-review-ui` | API 2A + 2B; VTT → draft → evidence → review trên UI thật |
| 4 | [3 — Một handoff thực tế](phase-3-handoff.md) | `feat/task-handoff` | Task đã Confirmed; chọn một provider; 15 bảng, UI gửi/đối soát |
| Có điều kiện | [4 — Decision Ledger](phase-4-decision-ledger.md) | `feat/decision-ledger` | Chỉ sau core 2A–3 đạt gate, còn thời gian; không bắt buộc để đóng core |
| Cuối đợt | [5 — Nghiệm thu và bàn giao](phase-5-acceptance.md) | `test/core-workflow-acceptance` | Luôn làm cho core; gồm phase 4 nếu đã chọn triển khai |

Mặc định mỗi phase một PR để dễ review. Có thể tách schema/worker/UI thành commit trong cùng PR; không merge một schema chưa có đường dùng/test rồi báo cả phase xong. Mặc định đợi phase phụ thuộc merge mới tạo nhánh kế tiếp. Agent có thể dùng fixture xác định để làm 2B/2C khi thiếu model, nhưng phải ghi rõ 2A chưa qua kiểm chứng inference thật; không công bố hoàn tất luồng AI.

## 4. Các bất biến áp dụng cho mọi phase

| Chủ đề | Quy tắc bắt buộc |
| --- | --- |
| Scope | Workspace là boundary. Mọi query/command/FK/evidence/notification phải cùng workspace, meeting và nguồn tương ứng. Không thêm Organization/ACL meeting/public sharing |
| Quyền | Active member được đọc; Owner/Manager/Member tạo meeting, nhập/sửa nguồn, yêu cầu analysis, sửa/bổ sung draft; Owner/Manager Confirm/Reject, handoff, supersede, archive meeting; Owner quản lý member/connection. Kiểm tra user active và membership hiện tại; không bỏ Owner active cuối |
| Bất biến nguồn | Transcript và outcome revisions append-only; outcome/run giữ source revision cố định. Outdated được suy từ nguồn hiện hành, không phải cờ người dùng sửa |
| Review | Chỉ Draft được sửa. Confirm exact latest revision, có Content evidence; Task có một owner member active, due date có thể null. Summary/Decision không có trường owner/due của task. Confirmed/Rejected terminal; Reject cần reason |
| Lịch sử | Transaction mutation + activity cùng commit. Human/System rõ ràng, không tạo user giả cho worker. Revision cũ và nguồn cũ vẫn đọc được |
| Nguồn mới | Draft cũ không Confirm; confirmed cũ vẫn là lịch sử, không handoff mới. Regenerate tạo run/outcome mới, không xóa/merge kết quả cũ |
| Concurrency | CAS `version`; thứ tự khóa Workspace → Meeting → Outcome → Handoff. Intake đang khóa workspace, cần giữ cùng thứ tự trong luồng mới để serialize với đổi nguồn/quyền; chưa cần tối ưu bỏ khóa workspace |
| Background | Không giữ transaction/lock qua LLM/provider. Claim có lease/token, commit trước I/O; completion kiểm tra token/version. Queue at-least-once, dedup theo business row, không hứa exactly-once |
| Bảo mật | Cookie + internal user + CSRF cho mutation, `no-store`, ProblemDetails an toàn. Không ghi transcript/prompt/token vào log, broker hay lỗi HTTP. Không nhận lệnh từ transcript để bypass review |
| Phạm vi tiểu luận | Một đích handoff, manual VTT, modular monolith. Không thêm bot/ASR, RAG/embeddings, chat, invitations/email, billing, task execution board, multi-provider hay đồng bộ hai chiều |

Archive giữ lịch sử và chặn ghi mới; không thêm hard-delete/purge trong các phase này. Run đã nhận có thể hoàn tất như lịch sử khi nguồn đổi; không được biến việc hoàn tất thành tự Confirm. Khi workspace/meeting archive trong lúc chạy, vẫn lưu kết quả của run đã nhận để truy vết, UI read-only; không phát sinh yêu cầu mới hoặc handoff.

## 5. Quyết định còn mở và phần vẫn làm được

| Quyết định | Trước khi nào phải có câu trả lời | Công việc độc lập có thể tiếp tục |
| --- | --- | --- |
| Model Ollama cụ thể, version/digest, tài nguyên/context window | Kiểm chứng inference thật và nhận run thật ở 2A | Schema, queue, validator, adapter contract, tests dùng synthetic model. Không tự tải/chọn model |
| Jira Cloud site/project/type, credentials, quyền truy cập, quy tắc assignee | Đã chọn Jira Cloud; chưa có site/credentials để kiểm chứng tạo issue thật | Code state machine/schema/outbox/API/worker/UI và adapter Jira đã có; xem [contract thực tế](../architecture/task-handoff.md) |
| Dataset được phép sử dụng, tiêu chí chất lượng và thời gian | Kết luận đánh giá phase 5 | Fixtures tổng hợp, đo metrics và báo giá trị quan sát; không tự đặt SLA rồi coi đã được duyệt |
| Retry/timeout/lease | Chốt cấu hình trước khi chạy worker | Đề xuất khởi đầu tối đa 3 attempts có backoff, timeout/lease theo model đo được; đây là mặc định kỹ thuật, không SLA |
| Retention/purge, account linking, workspace self-service, embeddings | Khi có yêu cầu riêng | Giữ archive, bootstrap admin, issuer+subject; không triển khai trước |

Tra cấu hình và tài liệu đã được bổ sung trong repo trước khi hỏi lại. Khi thật sự thiếu model/provider, hỏi đúng thông tin còn thiếu và tiếp tục phần độc lập; thời gian chờ không được coi là phê duyệt. Prompt/schema v1 là chi tiết implementation có version và tests, có thể đề xuất trong phase 2A mà không cần mở vòng duyệt mọi field.

## 6. Hợp đồng chung cho API và dữ liệu

- Prefix `/api/workspaces/{workspaceId}`; client không truyền actor/role để tự cấp quyền. Dùng DTO rõ ràng cho API mới; tránh trả EF entity hoặc mở rộng `ReadAsync(..., resource)` thành dispatcher tổng quát.
- API intake hiện dùng enum số (Owner=0, Manager=1, Member=2, Viewer=3; Active=0, Inactive=1). Đề xuất DTO mới dùng enum string có validation, camelCase; không đổi serializer toàn cục làm hỏng intake. Lưu enum DB theo CHECK/mapping hiện có.
- Lỗi mới có `extensions.code` ổn định trong ProblemDetails bên cạnh trace ID; giữ HTTP semantics của intake: 401 chưa có session/user, 403 thiếu quyền, 404 ngoài scope hoặc không tồn tại, 409 version/state/source/request-key conflict, 422 input nghiệp vụ, 503 thiếu cấu hình/dependency; CSRF sai giữ 400. Không bắt mọi DB exception thành 409; chỉ map constraint/concurrency đã nhận diện.
- Thời gian UTC, ngày hạn ISO `YYYY-MM-DD`; meeting time zone dùng IANA. Không lấy ngày import làm ngày họp. AI chỉ đề xuất nguyên văn owner/deadline, reviewer quyết định member/date.
- List mới đề xuất `{ items, nextCursor }`, limit mặc định 50/max 100, cursor opaque từ khóa sort ổn định + ID; lọc server-side trước pagination. Intake vẫn dùng `page` hiện tại (50, segment 200); không đổi đồng loạt. Evidence cần đọc segment theo ID hoặc tìm đúng trang, không giả định 200 dòng đầu là toàn bộ nguồn.
- Thêm migration và cập nhật snapshot; thử DB sạch **và** upgrade từ hai migration intake có dữ liệu. Scoped FKs + Restrict theo ERD; không xóa dữ liệu để migration pass. Các FK handoff/connection chỉ thêm khi có bảng ở phase 3.
- Mutation lấy trạng thái/quyền mới trong transaction. Nếu đổi policy/port dùng chung từ IntakeService, giữ regression tests của phase 1. Domain giữ quy tắc chuyển trạng thái thuần; Application điều phối/ports; Infrastructure thực thi DB/queue/provider; endpoint chỉ bind/validate/map response.

## 7. Quy trình nhánh, kiểm thử và bàn giao

Trước mỗi phase: đọc kế hoạch này và file phase, kiểm tra `git status --short --branch`, `git log`, diff với `origin/main`, các AGENTS.md áp dụng và thay đổi do người dùng tạo. Bảo toàn file local. Không reset/clean cưỡng bức. Ví dụ tạo nhánh phase 2A sau khi có network:

```bash
git fetch origin main
git switch -c feat/analysis-pipeline origin/main
```

Nếu nhánh đã tồn tại, kiểm tra rồi tiếp tục nó; không chạy lại `switch -c` hoặc thay nhánh làm mất công việc. Nếu phần phụ thuộc chưa merge, giữ nguyên phạm vi và mô tả dependency, không tự merge PR. Không sửa/publish cloud environment chỉ vì đang triển khai tính năng.

Dùng phiên bản repo: .NET SDK 8.0.424, EF/Npgsql 8 (hiện 8.0.11), Node 24.19.0, pnpm 11.19.0. Theo runbook intake để cấu hình `ConnectionStrings__Database`, migrations/bootstrap/HTTPS OIDC. `dotnet run` không tự đọc `.env`. `TEAMTRACE_TEST_DATABASE` phải trỏ DB PostgreSQL dành riêng cho test; không dùng DB người dùng. Chỉ dùng các biến có thật hoặc bổ sung biến mới vào `.env.example`/options/runbook, không ghi secret.

```bash
dotnet tool restore
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --configuration Release --no-restore -warnaserror
dotnet test TeamTrace.sln --configuration Release --no-build
dotnet format TeamTrace.sln --no-restore --verify-no-changes
pnpm --dir src/frontend install --frozen-lockfile
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
docker compose --env-file .env.example config --quiet
```

Chạy checks phù hợp với thay đổi; frontend thay đổi cần thêm Prettier trên file đã sửa và browser checks các luồng liên quan. Phase queue cần RabbitMQ integration fixture thật, phase provider cần adapter contract tests và kiểm chứng provider thật có quyền. CI hiện chỉ cấp PostgreSQL, phải bổ sung service/config/test readiness khi thêm broker tests; test môi trường thiếu không được âm thầm pass. Không lấy số test trong snapshot lịch sử làm kết quả lần chạy mới. Tài liệu thuần chỉ cần kiểm tra nội dung, đường dẫn và `git diff --check`.

Khi được yêu cầu thực hiện phase và mở PR: chia commit theo behavior/migration/tests/docs, stage đường dẫn cụ thể, kiểm tra `git diff --cached --name-only` để loại file local bị cấm. Push nhánh và PR về `main` sau khi hoàn thiện checks có thể chạy; không tự merge. Nếu thiếu model/provider thật, PR phải ghi rõ phần chưa kiểm chứng, không đánh dấu phase hoàn thành toàn bộ.

Mỗi PR phải bàn giao: vấn đề và behavior sau thay đổi; FR/UC đã đáp ứng; migration/config/run commands; API/schema version thực tế; tests đã chạy/kết quả và giới hạn; quyết định còn mở; file phase/context/runbook cập nhật. Ghi commit/PR và chứng cứ vào bảng dưới, không đánh dấu theo việc chỉ tạo file hoặc có scaffold.

| Phase | Trạng thái / cập nhật thực tế | Bằng chứng / phần còn thiếu |
| --- | --- | --- |
| 1 | Đã merge | PR #5; runbook intake |
| 2A | Đã triển khai pipeline, kiểm chứng synthetic; chưa đóng gate model thật | Implementation `a80f9a5` trên nhánh `feat/analysis-pipeline`; 126 backend tests đạt với PostgreSQL/RabbitMQ thật và synthetic model; migration `20261103073253_AddAnalysisPipeline`, [contract](../architecture/analysis-contract.md), [runbook](../architecture/analysis-development.md); model thật còn mở |
| 2B | Backend review/history/filter đã triển khai; UI chờ 2C | Implementation `2cf2732` trên nhánh `feat/outcome-review`; 150 backend tests đạt; migration `20261103080746_AddOutcomeReviewGuards`, [contract/bàn giao](../architecture/outcome-review-contract.md) |
| 2C | UI persisted đã triển khai, browser pipeline synthetic đã kiểm chứng | Implementation `1107fc9` trên nhánh `feat/persisted-review-ui`; 100 frontend/156 backend tests và browser pipeline đạt; [routes/runbook/bàn giao phase 3](../ui/persisted-review.md); model thật còn mở |
| 3 | Đã triển khai code Jira Cloud; gate provider thật pending | 15 bảng, exact preview, API/worker/UI, dedup/Unknown/reconcile; [contract/runbook](../architecture/task-handoff.md). Chưa có site/project/type/credentials nên chưa hoàn tất FR-09 |
| 4 | Đã merge Decision Ledger qua PR #12 (`15bf311`) | Backend `7215807`, UI `c56748e`, kiểm thử `14b2b9f`. Migration `20261107175848_AddDecisionLedger`. [Hợp đồng và bàn giao Phase 5](phase-4-decision-ledger.md) |
| 5 | Gói nghiệm thu synthetic và inference Ollama local đã kiểm chứng; chất lượng có người chấm, OIDC/Jira/deployment thật còn mở | Nhánh `test/core-workflow-acceptance` từ `15bf311`. [Báo cáo chứng cứ](../verification/core-workflow.md), [kết quả model](../verification/real-model.md), [demo/vận hành](../verification/demo-runbook.md) |

Prompt bàn giao có thể dùng: “Đọc `AGENTS.md`, `docs/implementation/README.md` và kế hoạch phase X; đối chiếu HEAD, thực hiện phần chưa có của phase X trên nhánh riêng; giữ baseline nghiệp vụ, chỉ commit các file thuộc phạm vi phase; hoàn tất kiểm thử và mở PR về main, báo rõ kiểm chứng còn thiếu.” Chỉ thực hiện phase được giao, không tự mở rộng sang phase tùy chọn.

Cập nhật phase 3 (03/11/2026): Jira Cloud đã được người dùng chọn. Code/schema/API/worker/UI và synthetic acceptance đã triển khai; gate tạo issue thật chưa đạt vì chưa có site/project/type/credentials. Xem docs/architecture/task-handoff.md. Những dòng bản đồ intake ở trên là mốc lịch sử. CI hiện đã có PostgreSQL, RabbitMQ và review-browser; không cần bổ sung lại broker service chỉ vì câu hướng dẫn cũ còn mô tả mốc intake.
