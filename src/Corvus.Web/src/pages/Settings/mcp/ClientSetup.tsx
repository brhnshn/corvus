import { useState } from 'react';
import { Copy, KeyRound } from 'lucide-react';
import { Modal } from '../../../components/ui/Modal';
import { Button } from '../../../components/ui/Button';
import { useI18n } from '../../../i18n';
import { clientConfigs } from '../../../utils/mcp';

function CopyButton({ value }: { value: string }) {
  const { t } = useI18n();
  const [status, setStatus] = useState<'copy' | 'copied' | 'failed'>('copy');
  async function copy() {
    try {
      await navigator.clipboard.writeText(value);
      setStatus('copied');
    } catch {
      setStatus('failed');
    }
  }
  return <Button size="sm" icon={<Copy size={14} />} onClick={copy}>{t(`mcp.${status}`)}</Button>;
}

export function ClientSetup() {
  const { t } = useI18n();
  return <details className="card p-4 text-xs">
    <summary className="cursor-pointer font-semibold">{t('mcp.setup')} · Streamable HTTP</summary>
    <p className="mt-3 text-[var(--text-secondary)]">{t('mcp.hint')}</p>
    <div className="grid gap-4 lg:grid-cols-2">
      {Object.entries(clientConfigs(window.location)).map(([name, config]) =>
        <div className="min-w-0" key={name}>
          <div className="my-2 flex flex-wrap justify-between items-center gap-2">{name}<CopyButton value={config} /></div>
          <pre className="rounded-lg bg-[var(--bg-subtle)] p-3 overflow-auto">{config}</pre>
        </div>)}
    </div>
  </details>;
}

export function TokenModal({ token, close }: { token: string; close: () => void }) {
  const { t } = useI18n();
  const [visible, show] = useState(false);
  return <Modal isOpen title="CORVUS_MCP_TOKEN" icon={<KeyRound size={18} />} subtitle={t('mcp.once')} onClose={close}>
    <code className="block break-all rounded-lg bg-[var(--bg-subtle)] p-3 text-xs">{visible ? token : '••••••••••••••••••'}</code>
    <div className="flex flex-wrap gap-2 mt-4">
      <CopyButton value={token} />
      <Button size="sm" onClick={() => show(!visible)}>{t(visible ? 'mcp.hide' : 'mcp.reveal')}</Button>
      <Button size="sm" variant="primary" onClick={close}>{t('common.close')}</Button>
    </div>
  </Modal>;
}
