import type { Language, TranslationDictionary } from './types';

export const dictionaries: Partial<Record<Language, TranslationDictionary>> = {};
const pending = new Map<Language, Promise<TranslationDictionary>>();

export function registerDictionary(language: Language, dictionary: TranslationDictionary) {
  dictionaries[language] = dictionary;
}

export function loadingDictionary() {
  return pending.size > 0;
}

export function loadDictionary(language: Language): Promise<TranslationDictionary> {
  const ready = dictionaries[language];
  if (ready) return Promise.resolve(ready);
  const loading = pending.get(language);
  if (loading) return loading;

  const source = language === 'en'
    ? import('./en').then(module => module.en)
    : import('./tr').then(module => module.tr);
  const request = source.then(dictionary => {
    registerDictionary(language, dictionary);
    return dictionary;
  }).finally(() => pending.delete(language));
  pending.set(language, request);
  return request;
}
