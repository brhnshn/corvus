import { useState, useLayoutEffect, useRef } from 'react';
import {
  readActiveSystem,
  pinSystem,
  applySystemEvent,
  setActiveSystem,
  ACTIVE_SYSTEM_CHANGED_EVENT,
  type ActiveSystem,
} from './activeSystemStore';

export function useActiveSystem(): {
  systemId: string;
  systemName: string;
  setActiveSystem: (id: string, name?: string) => void;
} {
  const [system, setSystem] = useState<ActiveSystem>(readActiveSystem);

  const initial = useRef(system);
  useLayoutEffect(() => {
    const release = pinSystem(initial.current);
    const handleSystemChange = (e: Event) => {
      const customEvent = e as CustomEvent<{ systemId?: string; systemName?: string } | undefined>;
      setSystem(applySystemEvent(customEvent.detail));
    };

    window.addEventListener(ACTIVE_SYSTEM_CHANGED_EVENT, handleSystemChange);
    return () => {
      release();
      window.removeEventListener(ACTIVE_SYSTEM_CHANGED_EVENT, handleSystemChange);
    };
  }, []);

  return {
    systemId: system.id,
    systemName: system.name,
    setActiveSystem,
  };
}
