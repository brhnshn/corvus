import React, { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import type { Language, TranslationDictionary, TranslationKey } from './types';
import { I18nContext, STORAGE_KEY, getInitialLanguage, translateKey } from './context';
import { dictionaries, loadDictionary } from './dictionaries';

export const I18nProvider: React.FC<{ children: ReactNode; initialLanguage?: Language; onChange?: (value: Language) => void }> = ({
  children,
  initialLanguage,
  onChange,
}) => {
  const [language, setLanguageState] = useState<Language>(() => initialLanguage ?? getInitialLanguage());
  const [dict, setDict] = useState(() => dictionaries[language]);
  const [pendingLanguage, setPending] = useState<Language>();
  const [failedLanguage, setFailed] = useState<Language>();
  const [fallback, setFallback] = useState<TranslationDictionary>();
  const revision = useRef(0);
  const invalidate = useCallback(() => { revision.current++; }, []);

  const change = useCallback(async (lang: Language, save = true) => {
    const id = ++revision.current;
    setFailed(undefined);
    setPending(lang);
    try {
      const next = await loadDictionary(lang);
      if (id !== revision.current) return false;
      setDict(next);
      setLanguageState(lang);
      if (save && language !== lang) {
        try { localStorage.setItem(STORAGE_KEY, lang); } catch { /* Storage may be blocked. */ }
        onChange?.(lang);
      }
      return true;
    } catch {
      if (id === revision.current) setFailed(lang);
      return false;
    } finally {
      if (id === revision.current) setPending(undefined);
    }
  }, [language, onChange]);

  useEffect(() => {
    let active = true;
    if (!dict) {
      loadDictionary(language).then(next => {
        if (active) setDict(next);
      }).catch(() => {
        if (active) setFailed(language);
      });
    }
    return () => { active = false; invalidate(); };
  }, [dict, language, invalidate]);

  useEffect(() => { document.documentElement.lang = language; }, [language]);

  const t = useMemo(() => {
    // A missing Turkish key still gets the English string. Complete Turkish
    // dictionaries never request the other language during startup.
    const missing = language === 'tr' && !fallback
      ? () => { void loadDictionary('en').then(setFallback).catch(() => {}); }
      : undefined;
    return (key: TranslationKey, params?: Record<string, string | number>) =>
      translateKey(dict, key, params, missing);
  }, [dict, fallback, language]);

  if (!dict) {
    const tr = language === 'tr';
    return <main lang={language} className="min-h-dvh grid place-items-center p-5">
      {failedLanguage ? <div className="card max-w-md p-5 space-y-4">
        <p role="alert">{tr ? 'Dil dosyası yüklenemedi. Bağlantınızı kontrol edin.' : 'Language file unavailable. Check your connection.'}</p>
        <div className="flex flex-wrap gap-2">
          <button className="btn btn-cloud" onClick={() => void change(language, false)}>{tr ? 'Tekrar dene' : 'Retry'}</button>
          <button className="btn" onClick={() => void change(tr ? 'en' : 'tr')}>{tr ? 'English' : 'Türkçe'}</button>
          <button className="btn" onClick={() => window.location.reload()}>{tr ? 'Sayfayı yenile' : 'Reload page'}</button>
        </div>
      </div> : <p role="status">{tr ? 'Yükleniyor…' : 'Loading…'}</p>}
    </main>;
  }

  return (
    <I18nContext.Provider value={{ language, setLanguage: change, pendingLanguage, failedLanguage, t }}>
      {children}
      {failedLanguage && <div role="alert" className="fixed inset-x-3 bottom-24 z-[100] mx-auto max-w-sm space-y-2 rounded-lg border border-[var(--status-down)] bg-[var(--bg-card)] p-3 text-sm shadow-lg">
        <p>{t('common.languageFailed')}</p>
        <div className="flex gap-2">
          <button type="button" className="btn btn-cloud" onClick={() => void change(failedLanguage)}>{t('common.retry')}</button>
          <button type="button" className="btn" onClick={() => setFailed(undefined)}>{t('common.close')}</button>
        </div>
      </div>}
    </I18nContext.Provider>
  );
};
