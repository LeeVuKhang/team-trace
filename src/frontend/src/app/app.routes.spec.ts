import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';
import { WorkspaceDirectory } from './core/state/workspace-directory';
describe('workspace routing', () => {
  beforeEach(() => {
    sessionStorage.clear();
    vi.stubGlobal('matchMedia', () => ({
      matches: false,
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
    }));
    TestBed.configureTestingModule({ providers: [provideRouter(routes)] });
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    sessionStorage.clear();
  });
  it('preserves legacy deep links and activates the workspace in the URL', async () => {
    const directory = TestBed.inject(WorkspaceDirectory);
    directory.createWorkspace('Different team', '');
    const harness = await RouterTestingHarness.create('/review/sprint-12');
    expect(TestBed.inject(Router).url).toBe('/w/product-team/review/sprint-12');
    expect(directory.active().id).toBe('product-team');
    expect(harness.routeNativeElement?.textContent).toContain('Sprint 12 planning');
  });
  it('updates data when the workspace parameter changes on the same page route', async () => {
    const directory = TestBed.inject(WorkspaceDirectory);
    const created = directory.createWorkspace('Research team', '')!;
    const harness = await RouterTestingHarness.create('/w/product-team/meetings');
    expect(harness.routeNativeElement?.textContent).toContain('Sprint 12 planning');
    await harness.navigateByUrl('/w/' + created.id + '/meetings');
    expect(directory.active().id).toBe(created.id);
    expect(harness.routeNativeElement?.textContent).not.toContain('Sprint 12 planning');
  });
  it('shows a clear unavailable state for unknown workspaces', async () => {
    const harness = await RouterTestingHarness.create('/w/missing/home');
    expect(TestBed.inject(Router).url).toBe('/workspace-unavailable');
    expect(harness.routeNativeElement?.textContent).toContain('Workspace not found');
  });
});
