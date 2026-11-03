# Class diagram, ORM và transaction

Trạng thái: **mô hình thiết kế đã được xác nhận**; trạng thái triển khai cụ thể xem [hướng dẫn intake](intake-development.md). Đọc [nghiệp vụ](README.md) và [ERD](erd.md) cùng tài liệu này.

## 1. Class diagram nghiệp vụ

Sơ đồ thể hiện hành vi, aggregate và các liên kết chính, không lặp toàn bộ cột DB. Các ID/phạm vi chi tiết tuân theo ERD. `Outcome` hiện là domain type thực tế sau phase 2B; scaffold `ReviewableOutcome` đã loại bỏ, không tạo hierarchy kế thừa chỉ để dùng ORM.

```mermaid
classDiagram
    class User {
        <<aggregate root>>
        Guid Id
        Disable()
    }
    class ExternalIdentity {
        string Issuer
        string Subject
        string Provider
    }
    class Workspace {
        <<aggregate root>>
        Guid Id
        int Version
        Archive()
        ChangeMemberRole()
    }
    class WorkspaceMember {
        Guid UserId
        MemberRole Role
        MembershipStatus Status
        Deactivate()
    }
    class Meeting {
        <<aggregate root>>
        Guid WorkspaceId
        string TimeZone
        int Version
        Archive()
    }
    class TranscriptRevision {
        <<immutable snapshot root>>
        Guid MeetingId
        int RevisionNo
        string SourceSha256
    }
    class TranscriptSegment {
        int SequenceNo
        string SpeakerLabel
        string Content
    }
    class AnalysisRun {
        <<aggregate root>>
        Guid TranscriptRevisionId
        AnalysisStatus Status
        Claim()
        Complete()
        Fail()
        Requeue()
    }
    class Outcome {
        <<aggregate root>>
        Guid WorkspaceId
        Guid TranscriptRevisionId
        OutcomeKind Kind
        ReviewStatus Status
        int Version
        Correct()
        Confirm()
        Reject()
        ProposeReplacement()
    }
    class OutcomeRevision {
        <<immutable>>
        int RevisionNo
        string Title
        string Body
        string ProposedOwnerText
        Guid OwnerMemberId
        string ProposedDueText
        DateOnly DueDate
    }
    class OutcomeEvidence {
        Guid SegmentId
        EvidencePurpose Purpose
    }
    class ActivityEvent {
        <<append only>>
        ActivityAction Action
        Guid ActorUserId
        Guid OutcomeRevisionId
        DateTimeOffset OccurredAt
    }
    class IntegrationConnection {
        <<aggregate root>>
        Guid WorkspaceId
        string Provider
        string CredentialRef
        Disable()
    }
    class TaskHandoff {
        <<aggregate root>>
        Guid OutcomeRevisionId
        Guid ConnectionId
        HandoffStatus Status
        Claim()
        Succeed()
        Fail()
        MarkUnknown()
        Reconcile()
    }
    class OutboxMessage {
        <<infrastructure record>>
        Guid Id
        string MessageType
        int SchemaVersion
    }
    class ReviewPolicy {
        ValidateEvidence()
        ValidateTaskOwner()
        ValidateCurrentSource()
    }
    class ReviewOutcomeHandler {
        <<application>>
        HandleAsync()
    }
    class IWorkspaceAuthorization {
        <<application port>>
        AuthorizeAsync()
    }
    class ITaskDestinationAdapter {
        <<application port proposed extension>>
        CreateTaskAsync()
        FindExistingAsync()
    }
    class HandoffDispatcher {
        <<infrastructure worker>>
        DispatchAsync()
    }

    User "1" *-- "1..*" ExternalIdentity
    Workspace "1" *-- "1..*" WorkspaceMember
    WorkspaceMember "0..*" --> "1" User
    Meeting "0..*" --> "1" Workspace : scoped by
    TranscriptRevision "0..*" --> "1" Meeting
    TranscriptRevision "1" *-- "1..*" TranscriptSegment
    AnalysisRun "0..*" --> "1" TranscriptRevision : fixed input
    Outcome "0..*" --> "0..1" AnalysisRun : AI origin
    Outcome "0..*" --> "1" TranscriptRevision : fixed source
    Outcome "1" *-- "1..*" OutcomeRevision
    OutcomeRevision "1" *-- "1..*" OutcomeEvidence
    OutcomeEvidence "0..*" --> "1" TranscriptSegment
    OutcomeRevision "0..*" --> "0..1" WorkspaceMember : task owner
    Outcome "0..*" --> "0..1" Outcome : supersedes candidate
    ActivityEvent "0..*" --> "0..1" OutcomeRevision : exact version
    TaskHandoff "0..*" --> "1" OutcomeRevision : approved payload
    TaskHandoff "0..*" --> "1" IntegrationConnection
    ReviewOutcomeHandler ..> IWorkspaceAuthorization
    ReviewOutcomeHandler ..> ReviewPolicy
    ReviewOutcomeHandler ..> Outcome
    ReviewOutcomeHandler ..> ActivityEvent
    HandoffDispatcher ..> TaskHandoff
    HandoffDispatcher ..> ITaskDestinationAdapter
    OutboxMessage ..> AnalysisRun : request by ID
    OutboxMessage ..> TaskHandoff : request by ID
```

Nullable theo ERD: `SpeakerLabel`, `ProposedOwnerText`, `OwnerMemberId`, `ProposedDueText`, `DueDate` có thể thiếu; sơ đồ rút gọn không thể hiện dấu `?` của C#. Một system activity không có actor user; các event review phải có.

Composition chỉ phạm vi sở hữu/vòng đời miền, **không** yêu cầu EF eager-load mọi revision và **không** cho phép database cascade delete lịch sử. Một workspace có thể có hàng nghìn meeting/outcome nhưng không phải một aggregate cần load tất cả khi đổi tên workspace.

## 2. Trách nhiệm theo lớp

| Lớp | Thành phần đề xuất | Trách nhiệm |
| --- | --- | --- |
| Domain | Outcome, revisions/evidence, ReviewPolicy, enums | Chặn chuyển trạng thái sai, giữ nguồn và snapshot; không biết HTTP/DbContext/RabbitMQ |
| Application | ImportTranscript, RequestAnalysis, ReviewOutcome, RequestHandoff handlers; IWorkspaceAuthorization | Điều phối quyền, đọc các aggregate cần thiết, transaction, kiểm tra exact revision và nguồn hiện hành |
| Infrastructure | Persistence mappings, outbox dispatcher, RabbitMQ consumer, Ollama adapter, task destination adapter | IO, lease, mapping, retry và cấu hình provider; không tự quyết định business confirmation |
| API / Worker | Endpoint hoặc message handler mỏng | Validate contract, ánh xạ identity nội bộ, cancellation, gọi use case và báo trạng thái |

Domain policy cần các dữ kiện đã tải như member active, nguồn hiện hành, evidence hợp lệ; không query DB ngầm trong entity. Quyền được kiểm tra từ dữ liệu hiện tại bởi application, không tin `ActorRole` hoặc `IsConfirmed` do client gửi. Phase 2B đã loại bỏ boolean scaffold `ReviewableOutcome.IsEligibleForHandoff`. Khi triển khai handoff phải kiểm tra **kind Task, source, owner, connection và quyền**; Confirmed không tự cấp quyền gửi.

Không cần tạo `ConfirmedTask` và `RejectedTask` như hai entity/bảng riêng. Cũng không cần abstract `BaseEntity<T>` sâu, một generic repository cho mọi bảng hoặc domain event bus riêng chỉ để mô hình có vẻ đầy đủ.

## 3. Các lựa chọn ORM

Người dùng đã xác nhận EF Core 8/PostgreSQL; DbContext, EF/Npgsql dependencies và migrations đã được bổ sung cho tám bảng đầu. Các class Outcome/Analysis/Handoff trong sơ đồ vẫn là thiết kế cho các phần tiếp theo.

**Theo lựa chọn của người dùng cho tài liệu đề xuất:** EF Core **8.x** + `Npgsql.EntityFrameworkCore.PostgreSQL` **8.x**, tương thích .NET 8/PostgreSQL 16 đang định hướng. Phần intake hiện pin EF/Npgsql 8.0.11 và có migration; phần analysis/outcome/handoff sẽ bổ sung sau. Nếu sau này chọn ORM khác, PK/FK, immutable snapshots, transaction và concurrency của ERD vẫn giữ nguyên; chỉ thay cơ chế mapping/unit of work.

### Mapping theo lựa chọn EF Core 8 đã xác nhận

| Mô hình | Mapping |
| --- | --- |
| User, ExternalIdentity, Workspace, Member, Meeting, TranscriptRevision, Segment, Run, Outcome, Revision, Activity, Outbox | Mỗi class/record lưu bền tương ứng một bảng; FK tường minh. Không cần split Domain model và persistence model thành hai bộ giống hệt nhau ở MVP |
| OutcomeKind | Enum + một class Outcome, **không dùng inheritance TPH/TPT/TPC**. Summary/Task/Decision khác policy; các cột task nullable ở revision và validate theo kind |
| OutcomeEvidence | Entity liên kết rõ ràng, không dùng many-to-many ẩn vì có scope và `purpose`. Composite PK gồm revision/segment/purpose |
| Transcript/Outcome revision | Setter private, factory/constructor kiểm tra hợp lệ; evidence và segment dùng collection chỉ đọc. Mapping backing field khi cần |
| Enums | `HasConversion<string>()` và CHECK constraint; không tự thay tên enum đã lưu khi refactor C# |
| Version | `IsConcurrencyToken()` với application tự tăng; EF không tự tăng `int version` chỉ vì gọi `IsConcurrencyToken` |
| UTC time / local date | `timestamp with time zone` cho thời điểm UTC, `date` cho DateOnly; Npgsql yêu cầu offset phù hợp, không trộn DateTime local/unspecified |
| JSONB | Chỉ connection configuration, activity metadata và handoff payload snapshot. Với EF/Npgsql 8 có thể dùng `JsonDocument`/mapping JSON được hỗ trợ; không nhét quan hệ lõi vào JSON |
| Scope | `HasAlternateKey(...)` + `HasPrincipalKey(...)` cho FK ghép theo bảng ERD; không chỉ thêm cột WorkspaceId rồi tạo FK đơn theo Id |
| Delete | `DeleteBehavior.Restrict` cho quan hệ lịch sử; không chấp nhận convention cascade mặc định một cách vô ý |

Không mặc định dùng EF owned type cho object optional mà **mọi cột đều nullable** trong cùng bảng: có thể không materialize như mong muốn. MVP ánh xạ task fields thành scalar nullable trên OutcomeRevision; có thể dùng value object ở tầng hành vi mà không buộc nó là owned entity.

Ví dụ cấu hình minh họa, **chưa phải mã biên dịch với các class hiện tại**:

```csharp
outcome.ToTable("outcome");
outcome.HasKey(x => x.Id);
outcome.HasAlternateKey(x => new
{
    x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id
});
outcome.Property(x => x.Version).IsConcurrencyToken();
outcome.Property(x => x.Kind).HasConversion<string>();
outcome.Property(x => x.Status).HasConversion<string>();

revision.HasOne<Outcome>()
    .WithMany()
    .HasForeignKey(x => new
    {
        x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.OutcomeId
    })
    .HasPrincipalKey(x => new
    {
        x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id
    })
    .OnDelete(DeleteBehavior.Restrict);

revision.HasIndex(x => new { x.OutcomeId, x.RevisionNo }).IsUnique();
```

Thực hiện mapping trong `TeamTrace.Infrastructure/Persistence`, không gắn attribute provider vào Domain. Các query list dùng `AsNoTracking()` + projection DTO; không lazy-loading để tránh N+1. Filter workspace tập trung giúp giảm quên điều kiện, nhưng global query filter không thay thế authorization hoặc FK. Chưa cần PostgreSQL row-level security trong MVP; nếu triển khai sau phải thiết kế scope/connection pooling riêng.

`DbContext` có thể đóng vai trò unit of work. Chỉ tạo port/repository theo use case hoặc aggregate khi có ích cho ranh giới Application; không tạo repository CRUD generic cho từng bảng để rồi lộ `IQueryable` khắp hệ thống. DTO/API model tách khỏi entities nhằm tránh overposting, vòng navigation serialization và rò rỉ metadata.

## 4. Ranh giới transaction và công việc nền

### Correction hoặc review

1. Xác minh session → User → membership và quyền hiện tại. Bắt đầu transaction; serialize phù hợp trên Workspace/Meeting khi quyền hoặc nguồn có thể đang thay đổi.
2. Tải Outcome, revision mới nhất và nguồn cần đối chiếu. Kiểm tra `expectedVersion` và `expectedRevisionId` do client gửi đúng bản đang xem.
3. Correction: tăng root Version bằng compare-and-swap, thêm revision/evidence mới, ghi activity. Confirm/Reject: chuyển trạng thái, tăng Version, ghi terminal review activity trỏ exact revision, tất cả cùng transaction.
4. Nếu concurrency token không khớp, unique constraint xung đột hoặc policy không đạt, rollback. HTTP báo conflict/validation/forbidden theo nguyên nhân; không nuốt lỗi rồi trả success.

Không dùng `MAX(revision_no)+1` thiếu khóa/version. Không ghi activity ở transaction khác rồi để timeline nói “đã xác nhận” khi trạng thái thực tế chưa commit. Các DTO đọc trạng thái cuối cùng không được tự ghép outcome row mới với một revision cũ đã cache.

### Request analysis và consumer

1. Transaction tạo Run + Outbox + Activity. Client request retry dùng cùng request_key; server đối chiếu payload/input, không trả một run khác nguồn chỉ vì key bị dùng lại.
2. Dispatcher claim outbox bằng lease, có thể dùng `FOR UPDATE SKIP LOCKED`; commit claim trước publish. RabbitMQ dùng durable queue, persistent message và publisher confirm; sau confirm mới mark Published bằng điều kiện lease token còn khớp. Crash giữa publish và mark có thể gửi lặp, đó là tình huống cần hỗ trợ.
3. Consumer claim Run bằng status/version + lease token, sau đó gọi model ngoài transaction. Duplicate khi Run đã Succeeded là no-op; khi Running còn lease thì không tạo lần xử lý đồng thời; lease hết hạn mới reclaim.
4. Transaction hoàn tất kiểm tra còn sở hữu lease, thêm tất cả Outcome/revision/evidence/activity và chuyển Run Succeeded. Ack broker sau commit. Crash sau commit trước ack không tạo outcome lần hai vì Run đã Succeeded.
5. Lỗi tạm thời retry có giới hạn; đề xuất ban đầu 3 attempts với backoff cấu hình, chưa phải SLA đã chốt. Requeue cập nhật cùng Run về Queued, đặt next_attempt_at và thêm **một outbox row mới** trong transaction; message cũ giữ nguyên Published. Consumer không claim trước next_attempt_at, kể cả khi nhận lại message cũ. Không retry output sai schema vô hạn. Lease expiry phải được theo dõi/renew để một lời gọi model chậm không bị coi là worker chết quá sớm.

Không thêm Inbox riêng ở bản này: trạng thái Run và lease đóng vai trò dedup theo đơn vị công việc. Nếu sau này message có nhiều side effect độc lập, xem lại nhu cầu Inbox thay vì giả định cơ chế này đủ cho mọi consumer.

### Request handoff và consumer

Tạo Handoff + Outbox + Activity cùng transaction, cố định approved outcome revision và payload snapshot. Unique `(outcome_id,connection_id)` chống hai yêu cầu tạo task cho cùng đích. Worker claim Sending và kiểm tra lại điều kiện trước gửi. Lease token ngăn worker cũ ghi kết quả DB, nhưng **không** thu hồi request bên ngoài đã gửi; vì vậy hết lease khi Sending phải chuyển sang đối soát/Unknown, không đơn giản tự claim lại rồi tạo task.

Definite failure trước khi side effect có thể retry có kiểm soát: cùng Handoff trở về Pending, giữ payload/idempotency key, đặt next_attempt_at và thêm outbox row mới trong transaction. Timeout hoặc mất kết nối sau khi gửi có thể là Unknown. Provider có idempotency thì dùng cùng key qua mọi lần gửi. Provider không có khả năng này cần correlation marker và đối soát; nếu không xác định được thì người dùng xử lý thủ công. Chỉ mark Succeeded sau response/đối soát hợp lệ, không sau khi queue nhận message.

Outbox không lưu content toàn bộ hoặc token. Handoff payload có nội dung nghiệp vụ cần bảo vệ theo quyền meeting; lỗi/log chỉ ghi mã an toàn và correlation ID. Provider response thô không được sao chép vào timeline.

## 5. Đối chiếu với repository hiện tại

| Hiện có | Khoảng trống với thiết kế |
| --- | --- |
| `ReviewableOutcome`: Id, Draft/Confirmed/Rejected, Confirm/Reject | Chưa có kind, nguồn, nội dung, actor, evidence, revision, member policy, concurrency hay persistence |
| OIDC Microsoft/Google và cookie session | Đã có internal User/ExternalIdentity và membership/authorization DB cho intake; không tự có quyền workspace khi login |
| `IMeetingSourceAdapter`, `ITaskDestinationAdapter` chỉ khai báo Provider | Chưa có import/create/reconcile contract. Các method ở class diagram là đề xuất mở rộng, không phải API hiện có |
| `ITranscriptProcessingPublisher.EnqueueAsync(meetingId)` | Cần chuyển sang request có run ID/fixed source revision; worker không được lấy nguồn hiện hành chỉ từ meeting ID |
| Worker chờ, chưa consume queue | Cần outbox dispatcher, consumer có lease/dedup, schema validation và adapter AI cấu hình rõ |
| UI sample `pending`, owner dạng text, quote, confirmed/handoff mẫu | Mapping pending → Draft tại boundary; owner text → proposed_owner_text, chưa tự biến thành member FK; quote cần thật sự nối tới segment nguồn |
| DbContext và migrations cho tám bảng intake đã có | EF Core/Npgsql 8 và PostgreSQL đã được chọn. Vector column/index chưa cần cho luồng transcript-to-task |

Vertical slice identity/membership + VTT intake đã được triển khai. Các ví dụ Outcome trong tài liệu vẫn là mapping minh họa cho giai đoạn sau; xem [hướng dẫn intake](intake-development.md) để chạy phần hiện có.
