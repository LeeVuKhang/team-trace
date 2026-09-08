# TeamTrace Project Context

## Source and interpretation

Primary source: `Lê Vũ Khang - Võ Hữu Lộc - TLCN.docx`, the September 2026 proposal _AI-Assisted Meeting Analysis and Task Management Platform with Multi-Tenant SaaS Integration_, reviewed on 2026-09-08.

References use Part I §§2–3, Part II Chapter 1 §1.2 (FR-01–FR-11; NFR-01–NFR-09), Chapter 2 §§2.1–2.4, and the abbreviation table. The DOCX remains outside this repository and is unavailable in GitHub clones.

The DOCX governs product intent; repository observations below describe implementation separately. See [AGENTS.md](AGENTS.md) for development instructions.

## Purpose and actors

TeamTrace reduces the effort of reviewing long meetings and identifying actionable outcomes. Discussions and execution span platforms, obscuring ownership, confirmation, and task origins.

It proposes summaries/tasks from transcripts and supports authorized evidence review, correction, and confirmation. It complements meeting platforms and project-management tools; execution remains in the destination system.

The proposal names organizational roles Owner, Manager, Member, and Viewer. Authorized reviewers inspect evidence and accept, correct, or reject drafts. Task owners are accountable for confirmed commitments. Permissions, membership, and tenant isolation are `TBD`.

## Functional scope

| Requirements | Intended capability                                                                                                                                                                        |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| FR-01–FR-02  | Import supported transcripts, including VTT, or receive meeting data through configured integrations. Manual import remains available when automatic intake is unavailable.                |
| FR-03–FR-04  | Generate draft summaries and identify potential decisions/tasks, including descriptions, owners, and deadlines where identifiable.                                                         |
| FR-05–FR-06  | Filter extracted tasks and inspect supporting transcript sections, including speaker and timestamp information where available.                                                            |
| FR-07–FR-08  | Allow authorized correction, confirmation, or rejection. Unconfirmed output remains draft and cannot become official or be handed off as confirmed tasks.                                  |
| FR-09–FR-10  | Transfer confirmed tasks through configured destinations, retain external references where available, and record proposals, corrections, reviews, and integration actions chronologically. |
| FR-11        | As a secondary capability, maintain a Decision Ledger and preserve earlier decisions with superseding relationships.                                                                       |

Part I §§3.1 and 3.5 prioritize the complete transcript-to-reviewed-task workflow. Complex governance, conflict resolution, workload management, extensive analytics, and broad integration coverage are secondary. Whisper transcription is optional; RAG-based decision search and conflict support are extensions.

A full conferencing system or replacement project-management platform is outside scope. Teams is a potential source, Jira a potential destination, and Slack another possible provider. Completion depends on APIs, time, and priorities.

## Architecture and workflow

Chapter 2 §2.1 specifies client–server communication, asynchronous analysis, and integration adapters.

1. A user uploads a supported transcript, or a configured integration supplies meeting data.
2. The backend coordinates processing through RabbitMQ.
3. AI analysis generates draft summaries, decisions, and tasks.
4. Results are associated with supporting transcript spans.
5. An authorized reviewer checks evidence, filters tasks, and corrects, confirms, or rejects proposals.
6. Confirmed outcomes become official; confirmed tasks may be handed to a configured execution system.
7. Evidence associations, review events, and integration history preserve traceability.

SignalR complements API communication with notifications; notifications do not replace backend confirmation controls. No autonomous-agent or orchestration framework is prescribed.

| Technology                | Proposed responsibility                                                            |
| ------------------------- | ---------------------------------------------------------------------------------- |
| ASP.NET Core on .NET 8    | Requests, authorization, review, processing coordination, and handoff              |
| Angular 17 or later       | Transcript submission, result inspection, filtering, evidence access, and review   |
| PostgreSQL with pgvector  | Relational records and support for vector retrieval                                |
| RabbitMQ                  | Asynchronous transcript-processing work                                            |
| SignalR                   | Server-to-client notifications                                                     |
| JWT / OAuth 2.0 / RBAC    | Backend authentication / controlled external access / organizational authorization |
| Ollama                    | Locally deployable language-model processing                                       |
| Docker and Docker Compose | Baseline on-premise deployment                                                     |
| Whisper, optional         | Local audio transcription                                                          |

The DOCX does not select EF Core, a particular language model, or a microservice topology.

## Non-functional requirements and constraints

- **NFR-01–NFR-02:** Organizational authorization governs access and confirmation. Sensitive content supports local AI processing; external AI requires explicit configuration and cannot be a silent fallback.
- **NFR-03–NFR-04:** Distinguish drafts from confirmed results. Users inspect evidence and correct uncertain output; extracted owners and deadlines are not verified facts.
- **NFR-05–NFR-06:** Preserve evidence/review associations and isolate provider communication through adapters.
- **NFR-07–NFR-09:** Support asynchronous processing, the specified stack, and on-premise deployment. Performance and concurrency targets require separate evaluation.

AI may misinterpret Vietnamese names, speakers, implicit responsibilities, and deadlines. Representative, anonymized, or mock transcripts may be needed because enterprise data access is limited. Evaluate summaries, extraction, human review, and integration reliability; numerical success thresholds are unspecified.

Despite the title's multi-tenant SaaS wording, SaaS is an optional direction. The body emphasizes on-premise processing and does not define a tenancy implementation.

## Domain terminology

- **Draft:** An AI proposal awaiting authorized review.
- **Source span:** Supporting transcript segment with speaker and timestamp where available.
- **Commitment:** Human-confirmed action item with an accountable owner and optional deadline/external reference.
- **Audit trail:** Chronological proposals, corrections, review outcomes, and integration actions.
- **Decision Ledger:** Official decisions with evidence, status, review history, and superseding relationships.
- **Supersede:** Replace a decision with a later approved decision while preserving the earlier record.

Vector similarity is not proof of correctness or conflict and cannot authorize an outcome.

## Current repository status

Snapshot: 2026-09-08. The layered .NET 8 scaffold has API and worker hosts. Angular 22 provides a shell and lazy dashboard, meetings, and review pages. These are scaffold choices.

The API has health/system endpoints and an empty SignalR hub. The worker waits without consuming messages. A sample domain object supports Draft, Confirmed, and Rejected states. Application defines adapter ports; Infrastructure provides options and placement notes. Compose describes supporting services.

The end-to-end workflow is incomplete: authentication, organizational authorization, persistence, intake, queue consumption, inference, real notifications, audit storage, and external handoff are not implemented. Tests cover scaffold/domain behavior and system endpoints, not AI quality or complete integrations.

## Unresolved decisions

`TBD`: tenancy and membership rules; identity provider and permission matrix; ORM/schema/migrations; AI model, prompts, extraction contract, and embeddings; formats beyond VTT and upload limits; provider priorities/permissions; retry, deduplication, and delivery policies; retention; evaluation datasets, metrics, and targets.
