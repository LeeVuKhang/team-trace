# Backend

The backend uses Clean Architecture dependency direction inside a modular monolith. Add business functionality as vertical slices under `TeamTrace.Application`, keep invariants in `TeamTrace.Domain`, and implement external details in `TeamTrace.Infrastructure`.

The API and worker are separate hosts so transcript processing can run asynchronously without splitting the core into premature microservices.

