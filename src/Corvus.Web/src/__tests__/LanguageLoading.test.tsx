import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { I18nProvider, useI18n } from '../i18n';
import * as store from '../i18n/dictionaries';
import { en } from '../i18n/en';
import { tr } from '../i18n/tr';
import { LanguageSwitch } from '../components/LanguageSwitch';

function Probe() {
  const { t } = useI18n();
  return <>
    <div>{t('common.refresh')}</div>
    <input aria-label="draft" />
    <LanguageSwitch />
  </>;
}

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  store.registerDictionary('en', en);
  store.registerDictionary('tr', tr);
  localStorage.clear();
});

it('loads only the preferred language and coalesces requests', async () => {
  delete store.dictionaries.tr;
  delete store.dictionaries.en;
  localStorage.setItem('corvus_language', 'tr');
  render(<I18nProvider><Probe /></I18nProvider>);
  expect(store.loadDictionary('tr')).toBe(store.loadDictionary('tr'));
  expect(await screen.findByText(tr.common.refresh)).toBeVisible();
  expect(store.dictionaries.en).toBeUndefined();
});

it('offers recovery if the initial dictionary is unavailable', async () => {
  delete store.dictionaries.en;
  vi.spyOn(store, 'loadDictionary').mockRejectedValueOnce(new Error('offline'));
  render(<I18nProvider initialLanguage="en"><Probe /></I18nProvider>);
  expect(await screen.findByRole('alert')).toHaveTextContent('Language file unavailable');
  fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
  expect(await screen.findByText(en.common.refresh)).toBeVisible();
});

it('keeps the current screen and draft after failure, then saves only a successful retry', async () => {
  const save = vi.fn();
  const loader = vi.spyOn(store, 'loadDictionary').mockRejectedValueOnce(new Error('offline'));
  render(<I18nProvider initialLanguage="en" onChange={save}><Probe /></I18nProvider>);
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'unsaved' } });
  fireEvent.click(screen.getByText('TR'));
  expect(await screen.findByRole('alert')).toHaveTextContent(en.common.languageFailed);
  expect(screen.getByText(en.common.refresh)).toBeVisible();
  expect(save).not.toHaveBeenCalled();
  expect(localStorage.getItem('corvus_language')).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: en.common.retry }));
  expect(await screen.findByText(tr.common.refresh)).toBeVisible();
  expect(screen.getByRole('textbox')).toHaveValue('unsaved');
  expect(loader).toHaveBeenCalledTimes(2);
  expect(save).toHaveBeenCalledWith('tr');
  expect(document.documentElement.lang).toBe('tr');
});

it('ignores a late response after selecting the active language again', async () => {
  const save = vi.fn();
  const slow = Promise.withResolvers<typeof tr>();
  vi.spyOn(store, 'loadDictionary').mockReturnValueOnce(slow.promise);
  render(<I18nProvider initialLanguage="en" onChange={save}><Probe /></I18nProvider>);
  fireEvent.click(screen.getByText('TR'));
  fireEvent.click(screen.getByText('EN'));
  await act(async () => slow.resolve(tr));
  await waitFor(() => expect(screen.queryByRole('status')).toBeNull());
  expect(screen.getByText(en.common.refresh)).toBeVisible();
  expect(save).not.toHaveBeenCalled();
});

it('loads English on demand if a Turkish entry is absent', async () => {
  delete store.dictionaries.en;
  const partial = structuredClone(tr);
  Reflect.deleteProperty(partial.common, 'refresh');
  store.registerDictionary('tr', partial);
  render(<I18nProvider initialLanguage="tr"><Probe /></I18nProvider>);
  expect(await screen.findByText(en.common.refresh)).toBeVisible();
  expect(document.documentElement.lang).toBe('tr');
});
