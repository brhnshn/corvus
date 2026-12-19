import { ArrowRight, Cpu, ShieldCheck, SlidersHorizontal } from 'lucide-react';
import { useI18n } from '../../i18n';
import { Button } from '../../components/ui/Button';

export type Preset = 'ram' | 'wide' | 'advanced';
const choices = [['ram', Cpu], ['wide', ShieldCheck], ['advanced', SlidersHorizontal]] as const;

export function AssistantChoices({ pick, busy }: {pick:(preset:Preset)=>void; busy:boolean}) {
  const { t } = useI18n();
  return <div className="setup-choices">
    {choices.map(([key, Icon]) => <Button variant="ghost" key={key} disabled={busy} onClick={() => pick(key)}>
      <Icon size={20}/><span><strong>{t(`setup.${key}`)}</strong><small>{t(`setup.${key}Info`)}</small></span>
      <ArrowRight size={16}/>
    </Button>)}
  </div>;
}
