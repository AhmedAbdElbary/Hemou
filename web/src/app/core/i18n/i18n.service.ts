import { Injectable, signal } from '@angular/core';
import enMessages from '../../../assets/i18n/en.json';

type TranslationTree = Record<string, unknown>;

@Injectable({
  providedIn: 'root',
})
export class I18nService {
  private readonly translations = signal<TranslationTree>(enMessages as TranslationTree);

  t(key: string): string {
    const parts = key.split('.');
    let current: unknown = this.translations();
    for (const part of parts) {
      if (current && typeof current === 'object' && part in (current as TranslationTree)) {
        current = (current as TranslationTree)[part];
      } else {
        return key;
      }
    }
    return typeof current === 'string' ? current : key;
  }
}
