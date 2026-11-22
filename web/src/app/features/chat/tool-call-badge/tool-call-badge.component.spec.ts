import { TestBed } from '@angular/core/testing';
import { ToolCallBadgeComponent } from './tool-call-badge.component';

describe('ToolCallBadgeComponent', () => {
  it('renders tool_call badges with status and summary', () => {
    const fixture = TestBed.createComponent(ToolCallBadgeComponent);
    fixture.componentRef.setInput('toolCalls', [
      { toolName: 'get_asset_details', summary: 'Executed read tool', status: 'Succeeded' },
      { toolName: 'create_work_order', summary: 'Rejected write tool', status: 'failed' },
    ]);
    fixture.detectChanges();

    const badges = (fixture.nativeElement as HTMLElement).querySelectorAll('.tool-call-badge');
    expect(badges.length).toBe(2);
    expect(badges[0].textContent).toContain('get_asset_details');
    expect(badges[0].classList.contains('failed')).toBe(false);
    expect(badges[1].classList.contains('failed')).toBe(true);
  });
});
