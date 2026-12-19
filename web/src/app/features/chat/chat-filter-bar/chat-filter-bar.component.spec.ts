import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ChatFilterOptions } from '../../../core/chat/chat-stream.service';
import { ChatFilterBarComponent } from './chat-filter-bar.component';

describe('ChatFilterBarComponent scope selector', () => {
  let fixture: ComponentFixture<ChatFilterBarComponent>;
  let emitted: ChatFilterOptions[];

  const chip = (scope: string) =>
    fixture.nativeElement.querySelector(`[data-testid="chat-scope-${scope}"]`) as HTMLButtonElement;

  const setFilter = async (filter: ChatFilterOptions) => {
    fixture.componentRef.setInput('filter', filter);
    fixture.detectChanges();
    await fixture.whenStable();
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [ChatFilterBarComponent] }).compileComponents();
    fixture = TestBed.createComponent(ChatFilterBarComponent);
    emitted = [];
    fixture.componentInstance.filterChange.subscribe((f) => emitted.push(f));
    await setFilter({});
  });

  it('renders Auto (Router), Docs, Code, and API Specs chips with Auto selected by default', () => {
    const labels = Array.from(fixture.nativeElement.querySelectorAll('.scope-chip') as NodeListOf<HTMLElement>).map((b) =>
      b.textContent?.trim(),
    );
    expect(labels).toEqual(['Auto (Router)', 'Docs', 'Code', 'API Specs']);
    expect(chip('auto').getAttribute('aria-pressed')).toBe('true');
    expect(chip('docs').getAttribute('aria-pressed')).toBe('false');
  });

  it('multi-selects specific scopes and replaces Auto', async () => {
    chip('code').click();
    expect(emitted.at(-1)?.scopes).toEqual(['code']);

    await setFilter(emitted.at(-1)!);
    chip('api_specs').click();
    expect(emitted.at(-1)?.scopes).toEqual(['code', 'api_specs']);

    await setFilter(emitted.at(-1)!);
    expect(chip('auto').getAttribute('aria-pressed')).toBe('false');
    expect(chip('code').getAttribute('aria-pressed')).toBe('true');
    expect(chip('api_specs').getAttribute('aria-pressed')).toBe('true');
  });

  it('selecting Auto clears specific scopes and clearing all scopes reverts to Auto', async () => {
    await setFilter({ scopes: ['docs', 'code'], source: 'repo-a' });
    chip('auto').click();
    expect(emitted.at(-1)).toEqual({ scopes: ['auto'], source: 'repo-a' });

    await setFilter({ scopes: ['docs'] });
    chip('docs').click();
    expect(emitted.at(-1)?.scopes).toEqual(['auto']);
  });
});
