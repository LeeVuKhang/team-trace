# TeamTrace Web

The Angular application is organized by responsibility:

```text
src/app/
  core/       Singleton configuration, auth state, HTTP interceptors
  layout/     Application shell and router outlets
  features/   Lazy-loaded business areas
  shared/     Reusable presentational code with no feature dependencies
```

Run the application:

```powershell
pnpm install --frozen-lockfile
pnpm start
```

Verify changes:

```powershell
pnpm test -- --watch=false
pnpm build
```

Use Angular CLI generators for new components and services so naming and project configuration remain consistent.
