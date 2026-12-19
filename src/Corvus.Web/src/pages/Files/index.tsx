import '../../components/ui/managedControls.css';
import { useEffect, useState } from 'react';
import { ArrowUp, Download, FileText, Folder, FolderPlus, Pencil, RefreshCw, Trash2, Upload } from 'lucide-react';
import { fetchJson } from '../../api/http';
import { useAccess } from '../../hooks/useCapabilities';
import { useActiveSystem } from '../../hooks/useActiveSystem';
import { getActiveSystemId } from '../../hooks/activeSystemStore';
import { useI18n } from '../../i18n';
import { formatBytes } from '../../utils/format';

type Entry = { name: string; directory: boolean; size: number; revision: string };
type Page = { entries: Entry[]; systemId: string; partial: boolean; data?: string };
type Command = { operation: 'list' | 'read' | 'mkdir' | 'upload' | 'rename' | 'delete' | 'save';
  name?: string; newName?: string; data?: string; revision?: string };
type Dialog = { operation: 'mkdir' | 'create' } | { operation: 'rename' | 'delete' | 'save'; entry: Entry };

function encode(data: Uint8Array) {
  let binary = '';
  for (const byte of data) binary += String.fromCharCode(byte);
  return btoa(binary);
}

export function FilesPage() {
  const { systemId, systemName } = useActiveSystem();
  const { admin } = useAccess();
  const { t } = useI18n();
  return admin ? <Browser key={systemId} id={systemId} name={systemName} /> : <p role="alert" className="text-[var(--status-down)]">{t('access.restricted')}</p>;
}

function Browser({ id, name }: { id: string; name: string }) {
  const { t } = useI18n();
  const [path, navigate] = useState('');
  return <section className="min-w-0 space-y-4">
    <div>
      <p className="text-sm text-[var(--text-secondary)] break-all">{name} · {id}</p>
      <h1 className="text-2xl font-semibold">{t('filesManager.title')}</h1>
      <p className="text-sm text-[var(--text-secondary)]">{t('filesManager.hint')}</p>
    </div>
    <Directory key={path} id={id} path={path} navigate={navigate} />
  </section>;
}

async function request(id: string, directory: string, command: Command, signal?: AbortSignal) {
  if (id !== getActiveSystemId()) throw new Error();
  const page = await fetchJson<Page>('/v1/systems/' + encodeURIComponent(id) + '/files', {
    method: 'POST', cache: 'no-store', signal, headers: { 'X-System-Id': id },
    body: JSON.stringify({ directory, ...command }),
  });
  if (page.systemId !== id || id !== getActiveSystemId() || !Array.isArray(page.entries)) throw new Error();
  return page;
}

function Directory({ id, path, navigate }: { id: string; path: string; navigate: (path: string) => void }) {
  const { t } = useI18n();
  const [page, setPage] = useState<Page>();
  const [error, setError] = useState<'failed' | 'limit' | 'conflict' | 'binary'>();
  const [version, refresh] = useState(0);
  const [busy, setBusy] = useState(false);
  const [dialog, setDialog] = useState<Dialog>();
  const [content, edit] = useState('');
  const [filename, rename] = useState('');
  const locked = busy || !!dialog;

  useEffect(() => {
    const controller = new AbortController();
    request(id, path, { operation: 'list' }, controller.signal)
      .then(data => { if (!controller.signal.aborted) setPage(data); })
      .catch(() => { if (!controller.signal.aborted) setError('failed'); });
    return () => controller.abort();
  }, [id, path, version]);

  function reload() {
    setPage(undefined); setError(undefined); setDialog(undefined); edit(''); rename(''); refresh(n => n + 1);
  }

  function openDialog(next?: Dialog, text = '') {
    setDialog(next); setError(undefined); edit(text); rename(next?.operation === 'rename' ? next.entry.name : '');
  }

  async function mutate(command: Command) {
    setBusy(true); setError(undefined);
    try { await request(id, path, command); reload(); }
    catch { setError('conflict'); }
    finally { setBusy(false); }
  }

  async function upload(file: File) {
    if (file.size > 262144) { setError('limit'); return; }
    setBusy(true);
    try { await mutate({ operation: 'upload', name: file.name, data: encode(new Uint8Array(await file.arrayBuffer())) }); }
    catch { setError('failed'); setBusy(false); }
  }

  async function read(entry: Entry, download: boolean) {
    setBusy(true); setError(undefined);
    try {
      const result = await request(id, path, { operation: 'read', name: entry.name, revision: entry.revision });
      if (typeof result.data !== 'string') throw new Error();
      const bytes = Uint8Array.from(atob(result.data), c => c.charCodeAt(0));
      if (download) {
        const link = document.createElement('a');
        link.href = URL.createObjectURL(new Blob([bytes], { type: 'application/octet-stream' }));
        link.download = entry.name;
        link.click();
        window.setTimeout(() => URL.revokeObjectURL(link.href), 30000);
      } else {
        try {
          if (bytes.includes(0)) throw new Error();
          openDialog({ operation: 'save', entry }, new TextDecoder('utf-8', { fatal: true, ignoreBOM: true }).decode(bytes));
        } catch { setError('binary'); }
      }
    } catch { setError('conflict'); }
    finally { setBusy(false); }
  }

  function submit() {
    if (!dialog || busy) return;
    const bytes = new TextEncoder().encode(content);
    if (bytes.length > 65536) { setError('limit'); return; }
    if (dialog.operation === 'mkdir') return mutate({ operation: 'mkdir', name: filename });
    if (dialog.operation === 'create') return mutate({ operation: 'upload', name: filename, data: encode(bytes) });
    if ('entry' in dialog) {
      const { name, revision } = dialog.entry;
      return mutate({ operation: dialog.operation, name, revision,
        data: dialog.operation === 'save' ? encode(bytes) : undefined,
        newName: dialog.operation === 'rename' ? filename : undefined });
    }
  }

  return <div className="space-y-3">
    <div className="flex items-center gap-2">
      <button className="btn btn-sm" disabled={locked || !path} aria-label={t('filesManager.up')}
        onClick={() => navigate(path.split('/').slice(0, -1).join('/'))}><ArrowUp size={16} /></button>
      <code className="flex-1 text-sm break-all" dir="ltr">/{path}</code>
      <button className="btn btn-sm" onClick={reload} disabled={locked}><RefreshCw size={15} />{t('filesManager.refresh')}</button>
    </div>
    {page && <div className="flex flex-wrap gap-2">
      <button disabled={locked} className="btn btn-sm" onClick={() => openDialog({ operation: 'mkdir' })}>
        <FolderPlus size={16} />{t('filesManager.mkdir')}</button>
      <button disabled={locked} className="btn btn-sm" onClick={() => openDialog({ operation: 'create' })}>
        <FileText size={16} />{t('filesManager.create')}</button>
      <label className="btn btn-sm btn-cloud cv-file-picker">
        <Upload size={16} />{t('filesManager.upload')}
        <input type="file" disabled={locked} className="absolute inset-0 opacity-0 cursor-pointer disabled:cursor-not-allowed w-full h-full"
          onChange={e => { const file = e.target.files?.[0]; e.target.value = ''; if (file) void upload(file); }} /></label>
    </div>}
    {busy && <span role="status" className="inline-flex items-center gap-2 text-sm text-[var(--text-secondary)]"><span className="spinner" aria-hidden="true" />{t('common.loading')}</span>}
    {error && <p role="alert" className="text-sm text-[var(--status-down)]">{t(`filesManager.${error}`)}</p>}
    {dialog && <form className="cv-control-panel p-3 space-y-3" onSubmit={e => { e.preventDefault(); void submit(); }}>
      <h2 className="font-medium break-all">{t(`filesManager.${dialog.operation}`)} {'entry' in dialog && dialog.entry.name}</h2>
      {dialog.operation === 'delete' && <p>{t('filesManager.deleteHint')}</p>}
      {dialog.operation !== 'delete' && dialog.operation !== 'save' &&
        <input className="cv-field w-full" aria-label={t('filesManager.name')} placeholder={t('filesManager.name')}
          required maxLength={128} value={filename} onChange={e => rename(e.target.value)} />}
      {(dialog.operation === 'save' || dialog.operation === 'create') &&
        <textarea className="cv-field w-full font-mono h-64 resize-y" aria-label={t('filesManager.content')} spellCheck={false}
          dir="ltr" value={content} onChange={e => edit(e.target.value)} />}
      <div className="flex gap-2">
        <button className={dialog.operation === 'delete' ? 'btn btn-sm btn-danger' : 'btn btn-sm btn-cloud'} disabled={busy}>{t('filesManager.confirm')}</button>
        <button type="button" className="btn btn-sm btn-ghost" disabled={busy} onClick={() => openDialog()}>{t('filesManager.cancel')}</button>
      </div>
    </form>}
    {page?.partial && <p className="text-sm">{t('filesManager.partial')}</p>}
    {!page ? !error && <span role="status" className="inline-flex items-center gap-2 text-sm text-[var(--text-secondary)]"><span className="spinner" aria-hidden="true" />{t('common.loading')}</span> : !page.entries.length ? <p>{t('filesManager.empty')}</p> :
      <ul className="divide-y divide-[var(--border-hairline)]">
        {page.entries.map(entry => <li key={entry.name} className="py-2 flex items-center gap-2 flex-wrap">
          <div className="flex-1 min-w-32 break-all text-sm">
            {entry.directory ? <button className="text-left hover:underline cursor-pointer max-md:min-h-11" disabled={locked}
              onClick={() => navigate(path ? path + '/' + entry.name : entry.name)}><Folder size={17} className="inline" /> {entry.name}</button> :
              <><FileText size={16} className="inline" /> {entry.name} <small className="block whitespace-nowrap text-[var(--text-secondary)] sm:inline">{formatBytes(entry.size)}</small></>}
          </div>
          <div className="flex items-center gap-1">
            {!entry.directory && <>
              <button disabled={locked || entry.size > 65536} className="btn btn-sm" onClick={() => read(entry, false)}>
                {t('filesManager.edit')}</button>
              <button disabled={locked || entry.size > 262144} className="btn btn-sm btn-ghost"
                aria-label={t('filesManager.download') + ' ' + entry.name} onClick={() => read(entry, true)}><Download size={15} /></button>
            </>}
            <button disabled={locked} className="btn btn-sm btn-ghost" aria-label={t('filesManager.rename') + ' ' + entry.name}
              onClick={() => openDialog({ operation: 'rename', entry })}><Pencil size={15} /></button>
            <button disabled={locked} className="btn btn-sm btn-ghost" aria-label={t('filesManager.delete') + ' ' + entry.name}
              onClick={() => openDialog({ operation: 'delete', entry })}><Trash2 size={15} /></button>
          </div>
        </li>)}
      </ul>}
  </div>;
}
