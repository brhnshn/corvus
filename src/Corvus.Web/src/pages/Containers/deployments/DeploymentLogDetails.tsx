import { useEffect, useState } from 'react';
import { deploymentsApi } from '../../../api/deployments';
import { useI18n } from '../../../i18n';
import { DeploymentTerminalLog } from './DeploymentTerminalLog';

export function DeploymentLogDetails({ id, heightClass }: { id: string; heightClass: string }) {
  const { t } = useI18n();
  const [logs, setLogs] = useState<string[]>();
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let cancelled = false;
    deploymentsApi.getDeploymentDetails(id).then(record => {
      if (!cancelled) setLogs(record.logOutput?.split('\n') ?? []);
    }).catch(() => { if (!cancelled) setFailed(true); });
    return () => { cancelled = true; };
  }, [id]);

  if (failed) return <p role="alert">{t('dashboard.loadFailed')}</p>;
  if (!logs) return <p role="status">{t('common.loading')}</p>;
  return <DeploymentTerminalLog logs={logs} heightClass={heightClass} />;
}
