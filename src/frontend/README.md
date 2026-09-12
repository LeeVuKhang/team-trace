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
pnpm exec ng test --watch=false
pnpm build
```

Use Angular CLI generators for new components and services so naming and project configuration remain consistent.


The workspace and account UI uses local sample data. Start at `/workspaces`, or use
`/w/product-team/home` for the original sample. See
[workspace UI notes](../../docs/ui/workspaces.md) for routes, reusable components,
storage migration, preview boundaries, and browser QA instructions.
