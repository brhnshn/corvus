import { useEffect, useRef } from 'react';
import { Check, Pause, Play, Server, SlidersHorizontal, Sparkles, UserRound } from 'lucide-react';
import { Button } from '../../components/ui/Button';
import { useI18n } from '../../i18n';
import type { useMotion } from './useMotion';
import { paint } from './landscape';
import './motion.css';

export function Landscape() {
  const ref = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const canvas = ref.current;
    if (!canvas || typeof ResizeObserver === 'undefined') return;
    let timer = 0;
    const observer = new ResizeObserver(() => {
      clearTimeout(timer);
      timer = window.setTimeout(() => paint(canvas), 90);
    });
    observer.observe(canvas);
    return () => { observer.disconnect(); clearTimeout(timer); };
  }, []);
  return <div className="setup-sky" aria-hidden="true"><canvas ref={ref} /></div>;
}

export function SetupHeader({ still, toggle }: ReturnType<typeof useMotion>) {
  const { t, language, setLanguage } = useI18n();
  const name = t(still ? 'setup.play' : 'setup.pause');
  return <header className="setup-header">
    <b><img src="/favicon.svg" alt="" width="34" height="34"/>Corvus</b>
    <Button size="sm" variant="ghost" onClick={() => setLanguage(language === 'tr' ? 'en' : 'tr')}>
      {language === 'tr' ? 'English' : 'Türkçe'}
    </Button>
    <Button variant="ghost" onClick={toggle} aria-label={name} title={name}>
      {still ? <Play size={17}/> : <Pause size={17}/>}
    </Button>
  </header>;
}

export function Motif({ step }: {step:number}) {
  if (!step) return <svg className="setup-orbit" aria-hidden="true" viewBox="0 0 360 210">
    {[0,1,2].map(i => <ellipse key={i} cx="180" cy="105" rx={163-i*26} ry={58+i*12}
      transform={'rotate('+(-14+i*14)+' 180 105)'} style={{animationDelay:i*95+'ms'}}/>)}
    <circle cx="48" cy="164" r="2"/><circle cx="296" cy="66" r="2.5"/><circle cx="105" cy="29" r="1.5"/>
    <image href="/favicon.svg" x="122" y="52" width="116" height="116"/>
  </svg>;
  const Icon = [UserRound, Server, SlidersHorizontal, Sparkles, Check][step - 1];
  return <div className="setup-motif" aria-hidden="true">
    {step === 4 && <><span><img src="/favicon.svg" alt="" width="32" height="32"/></span><i/></>}
    <span><Icon size={29} strokeWidth={1.4}/></span>
  </div>;
}
