# ERD và từ điển dữ liệu

Trạng thái: **schema logic đã được xác nhận; triển khai theo từng giai đoạn**. Đọc [phạm vi và giả định](README.md) trước khi dùng để tạo migration. Tên bảng dùng `snake_case`; tên class tương ứng ở [class diagram](domain-and-orm.md). Sơ đồ mô tả đích 15 bảng; tám bảng intake đã có migration/ORM, xem [hiện trạng và kế hoạch tiếp nối](../../implementation/README.md).

## 1. Sơ đồ quan hệ

Sơ đồ tập trung vào cardinality; các khóa ghép bảo vệ workspace/meeting/revision được mô tả ở mục 3. `0..*` không đồng nghĩa cho phép xóa cascade. Một TranscriptRevision hoặc OutcomeRevision đã công bố phải có ít nhất một segment/evidence tương ứng theo policy; FK đơn thuần không bảo đảm số lượng tối thiểu ở phía con.

```mermaid
erDiagram
    APP_USER ||--o{ EXTERNAL_IDENTITY : authenticates_as
    APP_USER ||--o{ WORKSPACE_MEMBER : joins
    WORKSPACE ||--|{ WORKSPACE_MEMBER : has
    WORKSPACE ||--o{ MEETING : contains
    MEETING ||--o{ TRANSCRIPT_REVISION : versions
    TRANSCRIPT_REVISION ||--|{ TRANSCRIPT_SEGMENT : contains
    TRANSCRIPT_REVISION ||--o{ ANALYSIS_RUN : input_for
    TRANSCRIPT_REVISION ||--o{ OUTCOME : source_for
    ANALYSIS_RUN o|--o{ OUTCOME : proposes
    OUTCOME ||--|{ OUTCOME_REVISION : has
    OUTCOME_REVISION ||--|{ OUTCOME_EVIDENCE : supported_by
    TRANSCRIPT_SEGMENT ||--o{ OUTCOME_EVIDENCE : cited_by
    WORKSPACE_MEMBER o|--o{ OUTCOME_REVISION : accountable_owner
    OUTCOME o|--o{ OUTCOME : supersedes_candidate
    WORKSPACE ||--o{ ACTIVITY_EVENT : records
    APP_USER o|--o{ ACTIVITY_EVENT : acts
    OUTCOME_REVISION o|--o{ ACTIVITY_EVENT : reviewed_or_corrected
    ANALYSIS_RUN o|--o{ OUTBOX_MESSAGE : analysis_request
    WORKSPACE ||--o{ INTEGRATION_CONNECTION : configures
    INTEGRATION_CONNECTION ||--o{ TASK_HANDOFF : destination
    OUTCOME_REVISION ||--o{ TASK_HANDOFF : exports
    TASK_HANDOFF o|--o{ OUTBOX_MESSAGE : handoff_request

    APP_USER {
        uuid id PK
        text display_name
        text email_hint
        timestamptz disabled_at
    }
    EXTERNAL_IDENTITY {
        uuid id PK
        uuid user_id FK
        text provider
        text issuer UK
        text subject UK
    }
    WORKSPACE {
        uuid id PK
        text name
        timestamptz archived_at
        int version
    }
    WORKSPACE_MEMBER {
        uuid id PK
        uuid workspace_id FK
        uuid user_id FK
        text role
        text status
    }
    MEETING {
        uuid id PK
        uuid workspace_id FK
        text title
        timestamptz held_at
        text time_zone
        timestamptz archived_at
        int version
    }
    TRANSCRIPT_REVISION {
        uuid id PK
        uuid workspace_id FK
        uuid meeting_id FK
        int revision_no
        text raw_source
        text source_sha256
    }
    TRANSCRIPT_SEGMENT {
        uuid id PK
        uuid workspace_id FK
        uuid meeting_id FK
        uuid transcript_revision_id FK
        int sequence_no
        text speaker_label
        bigint start_ms
        bigint end_ms
        text content
    }
    ANALYSIS_RUN {
        uuid id PK
        uuid workspace_id FK
        uuid meeting_id FK
        uuid transcript_revision_id FK
        text status
        uuid request_key UK
        text model_ref
        text prompt_version
        text output_schema_version
        int version
    }
    OUTCOME {
        uuid id PK
        uuid workspace_id FK
        uuid meeting_id FK
        uuid transcript_revision_id FK
        uuid analysis_run_id FK
        text kind
        text review_status
        uuid supersedes_outcome_id FK
        int version
    }
    OUTCOME_REVISION {
        uuid id PK
        uuid workspace_id FK
        uuid meeting_id FK
        uuid outcome_id FK
        uuid transcript_revision_id FK
        int revision_no
        text title
        text body
        text proposed_owner_text
        uuid owner_member_id FK
        text proposed_due_text
        date due_date
    }
    OUTCOME_EVIDENCE {
        uuid outcome_revision_id PK,FK
        uuid segment_id PK,FK
        uuid workspace_id FK
        uuid meeting_id FK
        uuid transcript_revision_id FK
        text purpose PK
    }
    ACTIVITY_EVENT {
        uuid id PK
        uuid workspace_id FK
        uuid meeting_id FK
        uuid actor_user_id FK
        text actor_kind
        text action
        uuid outcome_revision_id FK
        timestamptz occurred_at
        jsonb metadata
    }
    OUTBOX_MESSAGE {
        uuid id PK
        uuid workspace_id FK
        uuid analysis_run_id FK
        uuid handoff_id FK
        text message_type
        text status
        timestamptz available_at
        timestamptz lease_until
        int attempt_count
    }
    INTEGRATION_CONNECTION {
        uuid id PK
        uuid workspace_id FK
        text provider
        text base_url
        text credential_ref
        jsonb configuration
        text status
    }
    TASK_HANDOFF {
        uuid id PK
        uuid workspace_id FK
        uuid meeting_id FK
        uuid outcome_id FK
        uuid outcome_revision_id FK
        uuid connection_id FK
        uuid requested_by_user_id FK
        uuid idempotency_key UK
        jsonb payload_snapshot
        text status
        text external_id
        text external_url
        int version
    }
```

`issuer UK` và `subject UK` trên hình biểu diễn **một unique key ghép**, không phải hai unique key riêng. Tương tự, các quy tắc unique nghiệp vụ phải theo danh sách dưới đây. Với self-reference của Outcome, một predecessor có thể có nhiều draft thay thế, nhưng chỉ tối đa một successor Confirmed.

## 2. Từ điển dữ liệu tối thiểu

### Quy ước chung

- Các bảng thực thể có `id: uuid`, sinh phía application bằng UUID ngẫu nhiên; không phụ thuộc UUIDv7 trên .NET 8. Riêng evidence dùng khóa ghép.
- Thời điểm là `timestamptz`, lưu UTC, ánh xạ `DateTimeOffset` có offset 0. `date` là ngày hạn theo múi giờ meeting, ánh xạ `DateOnly?`; không đổi thành nửa đêm UTC rồi làm lệch ngày.
- `created_at` có ở mọi bảng thực thể; `requested_at`/`occurred_at` có thể là tên nghiệp vụ tương ứng, không cần nhân đôi cột cùng ý nghĩa. Actor người dùng dùng FK `app_user`, nullable chỉ cho hành động System có lý do rõ ràng.
- `version: integer NOT NULL` trên Workspace, Meeting, WorkspaceMember, AnalysisRun, Outcome, IntegrationConnection và TaskHandoff là concurrency token tăng khi thay đổi. `revision_no` là số thứ tự snapshot, không dùng lẫn với token.
- Những cột nullable được đánh dấu `?`; các cột còn lại bắt buộc. Các trường text do người dùng/AI cung cấp phải có giới hạn ở contract/validation; nội dung transcript/summary dùng PostgreSQL `text`, không mặc định cắt còn 255 ký tự.
- Enum nghiệp vụ lưu chuỗi có tập giá trị `CHECK` rõ ràng; không lưu số enum phụ thuộc thứ tự C#. Không thêm bảng lookup CRUD cho mỗi enum nhỏ, ổn định.

### Tài khoản và phạm vi dữ liệu — 4 bảng

| Bảng | Các trường bổ sung và nullability | Khóa/ràng buộc và ý nghĩa |
| --- | --- | --- |
| `app_user` | `display_name?`, `email_hint?`, `disabled_at?`, `created_at` | Email không unique và không dùng nối tài khoản. Disabled ngăn hành động mới, không xóa actor lịch sử |
| `external_identity` | `user_id`, `provider`, `issuer`, `subject`, `created_at` | FK user; UNIQUE `(issuer, subject)`. Giữ nguyên subject theo OIDC, issuer theo quy tắc normalization đã xác minh hiện có. Không lưu password/access token/refresh token |
| `workspace` | `name`, `created_by_user_id`, `created_at`, `archived_at?`, `version` | FK creator → user. Không cần `owner_user_id` dư thừa: role Owner nằm ở membership. Có ít nhất một Owner active bằng transaction/policy |
| `workspace_member` | `workspace_id`, `user_id`, `role`, `status`, `joined_at`, `version` | UNIQUE `(workspace_id,user_id)`. Role: Owner/Manager/Member/Viewer; status Active/Inactive. Reactivate cùng row, không tạo nhiều membership lịch sử trùng user/workspace |

### Meeting, nguồn và phân tích — 4 bảng

| Bảng | Các trường bổ sung và nullability | Khóa/ràng buộc và ý nghĩa |
| --- | --- | --- |
| `meeting` | `workspace_id`, `title`, `held_at?`, `time_zone`, `created_by_user_id`, `created_at`, `archived_at?`, `version` | `held_at` là lúc họp, không lấy thời điểm upload thay thế. `time_zone` là IANA ID, ví dụ `Asia/Ho_Chi_Minh`; thiếu ngày họp thì không suy hạn tương đối |
| `transcript_revision` | `workspace_id`, `meeting_id`, `revision_no`, `format`, `raw_source`, `source_sha256`, `created_by_user_id`, `created_at`, `change_reason?` | UNIQUE `(meeting_id,revision_no)`, `revision_no > 0`. Format đầu tiên `Vtt`. SHA-256 tính trên UTF-8 không BOM của chính `raw_source` đã lưu, giữ nguyên newline; không dùng hash làm khóa meeting. Intake phải từ chối encoding không hỗ trợ thay vì âm thầm sửa nội dung |
| `transcript_segment` | `workspace_id`, `meeting_id`, `transcript_revision_id`, `sequence_no`, `speaker_label?`, `start_ms?`, `end_ms?`, `content` | UNIQUE `(transcript_revision_id,sequence_no)`, `sequence_no > 0`, nội dung không rỗng. Hai mốc cùng null hoặc `0 ≤ start_ms < end_ms`. Cue VTT được chấp nhận phải có mốc hợp lệ; null chỉ dành cho nguồn tương lai thật sự không có timestamp. Không cấm các cue khác nhau chồng thời gian |
| `analysis_run` | `workspace_id`, `meeting_id`, `transcript_revision_id`, `requested_by_user_id`, `request_key`, `status`, `model_ref`, `prompt_version`, `output_schema_version`, `requested_at`, `started_at?`, `completed_at?`, `attempt_count`, `next_attempt_at?`, `lease_until?`, `lease_token?`, `error_code?`, `summary_count?`, `task_count?`, `decision_count?`, `version` | UNIQUE `(workspace_id,request_key)`. Model ref phải chứa version/digest bất biến nếu provider có; không tuyên bố deterministic chỉ nhờ lưu tên model. Error code an toàn, không lưu raw exception/token. Lease phục hồi job khi worker chết; next_attempt_at ngăn bản tin trùng kích hoạt retry quá sớm |

`format`, `model_ref`, `prompt_version`, `output_schema_version` là metadata đủ để biết lần chạy dùng nguồn/cấu hình nào. Chưa cần các bảng Model, PromptTemplate, Language hay FileAsset. Prompt implementation có thể version trong mã nguồn; metadata không được chứa credential.

### Kết quả và truy nguyên — 4 bảng

| Bảng | Các trường bổ sung và nullability | Khóa/ràng buộc và ý nghĩa |
| --- | --- | --- |
| `outcome` | `workspace_id`, `meeting_id`, `transcript_revision_id`, `analysis_run_id?`, `origin`, `kind`, `review_status`, `supersedes_outcome_id?`, `created_at`, `version` | Origin Ai/Manual; kind Summary/Task/Decision; review Draft/Confirmed/Rejected. Origin Ai yêu cầu run; Manual không có run. Transcript source cố định suốt vòng đời. Manual chỉ để người dùng bổ sung thiếu sót có evidence, chưa phải task tracker độc lập |
| `outcome_revision` | `workspace_id`, `meeting_id`, `outcome_id`, `transcript_revision_id`, `revision_no`, `title`, `body`, `proposed_owner_text?`, `owner_member_id?`, `proposed_due_text?`, `due_date?`, `created_by_user_id?`, `created_at` | UNIQUE `(outcome_id,revision_no)`. Revision 1 AI có actor null/System; correction bởi người dùng có actor. Các trường owner/due chỉ có nghĩa cho Task, Summary/Decision phải để null (application kiểm tra vì kind ở bảng cha). Revision bất biến; title/body không rỗng |
| `outcome_evidence` | `workspace_id`, `meeting_id`, `transcript_revision_id`, `outcome_revision_id`, `segment_id`, `purpose` | PK `(outcome_revision_id,segment_id,purpose)`; purpose Content/Owner/DueDate. FK ghép buộc cùng nguồn và meeting. Trích cả segment để đơn giản, không cần range offset/quote copy; thứ tự hiển thị theo segment sequence |
| `activity_event` | `workspace_id`, `meeting_id?`, `actor_kind`, `actor_user_id?`, `actor_role_at_time?`, `action`, `occurred_at`, `transcript_revision_id?`, `analysis_run_id?`, `outcome_revision_id?`, `handoff_id?`, `member_id?`, `connection_id?`, `reason?`, `correlation_id?`, `metadata?` | ActorKind Human/System; Human cần actor user, System không dùng user giả. Review action cần revision; Rejected cần reason; MemberChanged/ConnectionChanged cần member/connection tương ứng. FK có scope cho từng tham chiếu, không dùng cặp `entity_type/entity_id` không có FK. Metadata JSONB chỉ chứa chi tiết phụ, không thay các khóa và quan hệ chính |

Không lưu lại nội dung hiện tại ở cả `outcome` lẫn `outcome_revision`; đọc revision có `revision_no` lớn nhất. Không lưu `current_revision_id` nên không tạo vòng FK lúc insert. Confirmation gắn với revision mới nhất qua activity bất biến, dưới concurrency control của Outcome. Sau trạng thái kết thúc không được append revision nữa.

Mỗi revision phải có evidence Content. Owner/DueDate evidence chỉ khi có căn cứ; không bắt người dùng bịa timestamp/quote để điền đủ trường. Khi reviewer gán owner/hạn theo quyết định bổ sung ngoài phát ngôn, ghi nguồn thay đổi là Human và reason trong activity; không trình bày nó như thông tin AI đã tìm thấy trong transcript.

Review activity dùng `action = OutcomeConfirmed / OutcomeRejected`; unique index ngăn hai review kết thúc cho cùng outcome. Để có FK và unique theo đúng đối tượng, các event liên quan outcome còn có `outcome_id?`, gắn cặp `(outcome_id,outcome_revision_id)` tới revision. Với action outcome, cả hai trường bắt buộc; các action khác có thể null.

Các action tối thiểu: `MeetingCreated`, `MeetingArchived`, `TranscriptImported`, `TranscriptRevised`, `AnalysisRequested`, `AnalysisSucceeded`, `AnalysisFailed`, `OutcomeProposed`, `OutcomeCorrected`, `OutcomeConfirmed`, `OutcomeRejected`, `HandoffRequested`, `HandoffSucceeded`, `HandoffFailed`, `HandoffUnknown`, `MemberChanged`, `ConnectionChanged`. `metadata` có thể giữ số lượng kết quả, mã lý do và ID tương quan; trạng thái, FK và lý do reject vẫn có cột/ràng buộc tường minh. Run status terminal/queued và outbox status phải có CHECK đúng tập giá trị ở migration.

### Bảng kỹ thuật — 1 bảng

| Bảng | Các trường và nullability | Khóa/ràng buộc và ý nghĩa |
| --- | --- | --- |
| `outbox_message` | `workspace_id`, `analysis_run_id?`, `handoff_id?`, `message_type`, `schema_version`, `status`, `created_at`, `available_at`, `lease_until?`, `lease_token?`, `attempt_count`, `published_at?`, `last_error_code?` | PK id cũng là message ID. Loại AnalysisRequested cần run và không có handoff; HandoffRequested cần handoff và không có run. Không unique theo run/handoff: một lần lên lịch retry hợp lệ có thể tạo message mới cho cùng business ID; dedup ở trạng thái Run/Handoff. Payload queue chỉ cần ID + schema version; không nhân bản transcript/token vào broker |

### Handoff một chiều — 2 bảng

| Bảng | Các trường bổ sung và nullability | Khóa/ràng buộc và ý nghĩa |
| --- | --- | --- |
| `integration_connection` | `workspace_id`, `provider`, `base_url`, `configuration`, `credential_ref`, `status`, `created_by_user_id`, `created_at`, `version` | Config JSONB chỉ cho thông số đích như project/type; các trường provider/base_url/credential_ref có cột riêng. Status Enabled/Disabled. Credential reference trỏ secret store/configuration bảo vệ, không có token trong DB/UI; không khẳng định connection thành công chỉ vì đã lưu config |
| `task_handoff` | `workspace_id`, `meeting_id`, `outcome_id`, `outcome_revision_id`, `connection_id`, `requested_by_user_id`, `idempotency_key`, `payload_snapshot`, `status`, `attempt_count`, `next_attempt_at?`, `lease_until?`, `lease_token?`, `external_id?`, `external_url?`, `requested_at`, `completed_at?`, `last_error_code?`, `version` | UNIQUE `(workspace_id,idempotency_key)` và `(outcome_id,connection_id)`; một task chỉ tạo một remote task mỗi connection trong MVP. Retry dùng lại row/key, không tạo handoff mới. Payload snapshot giữ chính xác title/body/due/assignee được gửi nhưng không có token; quyền truy cập như nội dung meeting |

`Succeeded` yêu cầu external ID và completed_at. `Unknown` có thể đã có task bên provider; `external_id` chỉ được điền khi đã kiểm chứng. Không xem URL do AI trả về là địa chỉ tin cậy; base URL và external link cần kiểm tra scheme/host ở adapter. Chỉnh sửa cấu hình connection không sửa payload của handoff đã tạo; đổi đích project/host/provider phải tạo connection mới, không dùng retry để gửi sang nơi khác. Credential có thể rotate qua cùng reference.

## 3. Khóa ngoại và bảo vệ phạm vi

UUID khó đoán không phải authorization. Dùng query có scope workspace và kiểm tra quyền ở application; FK ghép ngăn quan hệ dữ liệu bị nối chéo do lỗi code hoặc ID giả. Các cột scope lặp lại là chủ ý để tạo FK, không phải bản sao tên hoặc nội dung nghiệp vụ.

Các khóa được tham chiếu dưới đây phải có PK/UNIQUE tương ứng; các FK bắt buộc đều NOT NULL. PostgreSQL không tự tạo index cho phía con của FK.

| Bảng con / cột | Bảng cha / cột tham chiếu | Bảo đảm |
| --- | --- | --- |
| Member `(workspace_id)`, `(user_id)` | Workspace `(id)`, User `(id)` | Membership hợp lệ; thêm UNIQUE `(workspace_id,id)` để owner FK dùng được |
| Meeting `(workspace_id)` | Workspace `(id)` | Meeting thuộc một workspace; thêm UNIQUE `(workspace_id,id)` |
| TranscriptRevision `(workspace_id,meeting_id)` | Meeting `(workspace_id,id)` | Nguồn đúng workspace; thêm UNIQUE `(workspace_id,meeting_id,id)` |
| Segment `(workspace_id,meeting_id,transcript_revision_id)` | TranscriptRevision `(workspace_id,meeting_id,id)` | Segment thuộc đúng revision; thêm UNIQUE `(workspace_id,meeting_id,transcript_revision_id,id)` |
| Run `(workspace_id,meeting_id,transcript_revision_id)` | TranscriptRevision `(workspace_id,meeting_id,id)` | Cố định input; thêm UNIQUE `(workspace_id,meeting_id,transcript_revision_id,id)` trên Run |
| Outcome `(workspace_id,meeting_id,transcript_revision_id)` | TranscriptRevision `(workspace_id,meeting_id,id)` | Manual outcome cũng phải có nguồn |
| Outcome `(workspace_id,meeting_id,transcript_revision_id,analysis_run_id?)` | Run `(workspace_id,meeting_id,transcript_revision_id,id)` | Khi có run, bắt buộc cùng meeting và nguồn. Null run chỉ hợp lệ với origin Manual |
| Revision `(workspace_id,meeting_id,transcript_revision_id,outcome_id)` | Outcome `(workspace_id,meeting_id,transcript_revision_id,id)` | Không đổi nguồn trong lúc correction; khai báo UNIQUE khóa cha này |
| Revision `(workspace_id,owner_member_id?)` | Member `(workspace_id,id)` | Owner thuộc cùng workspace; trạng thái Active vẫn cần application kiểm tra |
| Evidence `(workspace_id,meeting_id,transcript_revision_id,outcome_revision_id)` | Revision `(workspace_id,meeting_id,transcript_revision_id,id)` | Khai báo UNIQUE khóa cha này |
| Evidence `(workspace_id,meeting_id,transcript_revision_id,segment_id)` | Segment `(workspace_id,meeting_id,transcript_revision_id,id)` | Không lấy evidence từ run/meeting/nguồn khác |
| Activity `(workspace_id,meeting_id?)` | Meeting `(workspace_id,id)` | Meeting-scope event đúng workspace; event quản trị workspace có thể không có meeting |
| Activity `(workspace_id,meeting_id,outcome_id,outcome_revision_id)` khi có outcome | Revision `(workspace_id,meeting_id,outcome_id,id)` | Thêm UNIQUE khóa cha này; CHECK buộc đủ bộ cột khi có outcome |
| Activity `(workspace_id,meeting_id,transcript_revision_id?)` / `(workspace_id,meeting_id,analysis_run_id?)` | TranscriptRevision / Run `(workspace_id,meeting_id,id)` | Mỗi target cần đúng scope; thêm UNIQUE tương ứng cho Run |
| Activity `(workspace_id,meeting_id,handoff_id?)` | Handoff `(workspace_id,meeting_id,id)` | Handoff event đúng phạm vi; thêm UNIQUE tương ứng |
| Activity `(workspace_id,member_id?)` / `(workspace_id,connection_id?)` | Member / Connection `(workspace_id,id)` | Đối tượng thay đổi quản trị đúng workspace; event không có meeting nếu chỉ đổi membership/connection |
| Connection `(workspace_id)` | Workspace `(id)` | Thêm UNIQUE `(workspace_id,id)` |
| Handoff `(workspace_id,meeting_id,outcome_id,outcome_revision_id)` | Revision `(workspace_id,meeting_id,outcome_id,id)` | Exact snapshot cần xuất; kind/status vẫn kiểm tra application |
| Handoff `(workspace_id,connection_id)` | Connection `(workspace_id,id)` | Không gửi task sang cấu hình workspace khác |
| Outbox `(workspace_id,analysis_run_id?)` / `(workspace_id,handoff_id?)` | Run / Handoff `(workspace_id,id)` | Thêm UNIQUE các khóa cha; CHECK theo message_type, không dùng ID target không ràng buộc |
| Outcome `(workspace_id,supersedes_outcome_id?)` | Outcome `(workspace_id,id)` | Cho Decision thay nhau xuyên meeting nhưng trong cùng workspace |

Activity có thể có nhiều target khi một hành động liên quan nguồn/run/outcome. Những FK riêng chỉ bảo đảm từng target đúng scope; application còn phải kiểm tra chúng mô tả **cùng một hành động** và đúng nguồn/run của outcome, không ghép các target ngẫu nhiên cùng meeting.

Không xóa cascade từ User/Workspace/Meeting/Outcome/Connection vào lịch sử. Bản đầu dùng `ON DELETE RESTRICT` cho FK; archive hoặc disable thay vì hard-delete. Revision/evidence/activity là append-only qua application, có thể dùng quyền DB để cấm UPDATE/DELETE trên các bảng bất biến; migration/purge dùng quyền riêng. Một CHECK không thể chặn hành vi thay đổi row theo thời gian.

ERD mô tả trạng thái cuối của luồng 15 bảng. Nếu triển khai theo giai đoạn, các cột/FK `handoff_id` trong activity/outbox chỉ thêm ở migration handoff sau khi có bảng đích; không tạo FK tới một bảng chưa tồn tại và không vì vậy bỏ ràng buộc trong schema cuối.

## 4. Constraints, index và concurrency

### Có thể bảo đảm trực tiếp bằng database

- PK, FK có scope, NOT NULL, unique identity/membership/revision/evidence và enum CHECK.
- `revision_no > 0`, `version > 0`, `attempt_count >= 0`, số lượng outcome không âm khi đã có kết quả.
- Segment timestamp cùng null hoặc cặp hợp lệ; `supersedes_outcome_id <> id`.
- Origin/run tương ứng; actor_kind/user tương ứng; target outbox tương ứng message_type.
- Activity có action OutcomeConfirmed/OutcomeRejected yêu cầu outcome/revision và Human actor; reject có reason không rỗng.
- UNIQUE partial `activity_event(outcome_id) WHERE action IN ('OutcomeConfirmed','OutcomeRejected')`: một terminal review cho mỗi outcome, không phải mỗi revision.
- UNIQUE partial `outcome(workspace_id,supersedes_outcome_id) WHERE review_status = 'Confirmed' AND supersedes_outcome_id IS NOT NULL`: tối đa một replacement đã duyệt cho một decision.
- UNIQUE `task_handoff(outcome_id,connection_id)`; unique idempotency keys; `Succeeded` yêu cầu external ID/completed_at.

### Phải bảo đảm bằng application trong transaction

- Actor có quyền trong workspace, workspace/user/member chưa bị vô hiệu hóa; không tự cấp role từ OIDC.
- Có ít nhất một Owner active; khóa workspace khi thay role/member để hai lệnh không cùng xóa Owner cuối.
- Revision đã có segment/evidence; evidence hỗ trợ đúng nội dung cần duyệt. FK không chứng minh chất lượng bằng chứng.
- Chỉ Draft mới append revision/duyệt; owner Task active và có nội dung; Summary/Decision không có trường task.
- Confirm exact revision mới nhất; run/source đúng và chưa outdated; outcome/history đồng bộ trạng thái.
- Handoff chỉ Task Confirmed từ revision đã duyệt; source/owner/permission/connection được kiểm tra lại trước gửi.
- Supersede chỉ Decision, target đang có hiệu lực, không cycle. Duyệt replacement, kiểm tra target và ghi activity cùng transaction; unique index xử lý cuộc đua hai replacement.

Không viết PostgreSQL CHECK chứa truy vấn sang bảng cha. Những bất biến nhiều row cần service/transaction (và trigger chỉ khi thật sự cần ở một bước sau).

### Index phục vụ truy vấn thật

| Index ngoài PK/UNIQUE | Truy vấn |
| --- | --- |
| `workspace_member(user_id,workspace_id)` | Workspace của user |
| `meeting(workspace_id,created_at DESC,id)` | Danh sách meeting với keyset pagination |
| Unique `(meeting_id,revision_no)` và `(outcome_id,revision_no)` | Bản nguồn/nội dung mới nhất bằng ORDER BY revision_no DESC LIMIT 1; PostgreSQL có thể backward-scan index |
| `analysis_run(meeting_id,requested_at DESC,id)` | Lịch sử phân tích theo meeting |
| `outcome(workspace_id,kind,review_status,meeting_id,id)` | Danh sách task/decision cần duyệt hoặc đã duyệt |
| `outcome_revision(workspace_id,owner_member_id,due_date)` khi owner có giá trị | Lọc theo người và hạn; truy vấn vẫn phải chọn revision mới nhất, không liệt kê revision cũ thành task mới |
| `outcome_evidence(segment_id)` | Tìm kết quả phụ thuộc một đoạn nguồn |
| `activity_event(workspace_id,occurred_at DESC,id)` và `(meeting_id,occurred_at DESC,id)` | Timeline có thứ tự ổn định, không dựa timestamp đơn lẻ |
| `outbox_message(available_at,id)` WHERE status = Pending; `(lease_until)` WHERE status = Processing | Poll/reclaim outbox |
| `analysis_run(lease_until)` WHERE status = Running; `task_handoff(lease_until)` WHERE status = Sending | Tìm việc bị gián đoạn; handoff hết lease phải đối soát kết quả trước gửi lại |

Rà soát index phía con cho FK khi tạo migration, tránh thêm index trùng prefix của unique index sẵn có. Chưa cần partitioning, GIN cho mọi JSONB, vector index hoặc Elasticsearch.

### Khóa khi có cạnh tranh

Correction/review dùng compare-and-swap `version` trên Outcome; chỉnh nguồn và thao tác Confirm/Handoff cùng serialize ngắn trên row Meeting để không duyệt nguồn vừa hết hiện hành. Thứ tự khóa thống nhất: Workspace (nếu cần kiểm tra quyền đang thay đổi) → Meeting → Outcome → Handoff. Tạo transcript revision mới khóa Meeting trước khi cấp số; số outcome revision mới chỉ cấp sau khi giữ được version của Outcome. Transaction thất bại thì rollback cả snapshot lẫn activity.

Không giữ DB transaction/row lock qua lời gọi LLM hoặc provider. Worker claim/lease và commit trước khi gọi; khi hoàn tất kiểm tra lại lease token và version để worker cũ không ghi đè worker mới. Quyền có thể thay đổi sau thời điểm kiểm tra cuối trước request bên ngoài; đây là giới hạn side effect phân tán, cần ghi rõ thời điểm kiểm tra và không hứa thu hồi được một task đã được provider tạo.
