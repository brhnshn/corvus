import { invalidateCache } from '../api/http';

export const ACTIVE_SYSTEM_ID_KEY = 'corvus_active_system_id';
export const ACTIVE_SYSTEM_NAME_KEY = 'corvus_active_system_name';
export const ACTIVE_SYSTEM_CHANGED_EVENT = 'corvus_active_system_changed';
export const DEFAULT_SYSTEM_ID = 'local-host';
export const DEFAULT_SYSTEM_NAME = 'Host';

export interface ActiveSystem {
  id: string;
  name: string;
}

// localStorage seeds new tabs. Mounted tabs keep their own confirmed target,
// so another tab cannot retarget a pending action before a storage event.
let pinned: ActiveSystem | undefined;
let subscribers = 0;

export function pinSystem(initial: ActiveSystem) {
  pinned ??= initial;
  subscribers++;
  return () => {
    if (--subscribers === 0) pinned = undefined;
  };
}

export function readActiveSystem(): ActiveSystem {
  return pinned ?? readStoredSystem();
}

export function applySystemEvent(detail?: {systemId?: string; systemName?: string}): ActiveSystem {
  const fallback = readStoredSystem();
  pinned = {id: detail?.systemId || fallback.id, name: detail?.systemName || fallback.name};
  return pinned;
}

function readStoredSystem(): ActiveSystem {
  if (typeof window === 'undefined') {
    return { id: DEFAULT_SYSTEM_ID, name: DEFAULT_SYSTEM_NAME };
  }
  try {
    const id = localStorage.getItem(ACTIVE_SYSTEM_ID_KEY) || DEFAULT_SYSTEM_ID;
    const name = localStorage.getItem(ACTIVE_SYSTEM_NAME_KEY) || DEFAULT_SYSTEM_NAME;
    return { id, name };
  } catch {
    return { id: DEFAULT_SYSTEM_ID, name: DEFAULT_SYSTEM_NAME };
  }
}

/** React dışı kod (fetch yardımcıları, SSE vb.) için senkron okuyucu. */
export function getActiveSystemId(): string {
  return readActiveSystem().id;
}

export function setActiveSystem(id: string, name?: string): void {
  const resolvedName = (name && name.trim()) ? name : (id === DEFAULT_SYSTEM_ID ? DEFAULT_SYSTEM_NAME : id);
  if (subscribers) pinned = { id, name: resolvedName };
  if (typeof window !== 'undefined') {
    try {
      localStorage.setItem(ACTIVE_SYSTEM_ID_KEY, id);
      localStorage.setItem(ACTIVE_SYSTEM_NAME_KEY, resolvedName);
    } catch {
      // storage quota or permission error fallback
    }
  }
  invalidateCache();
  if (typeof window !== 'undefined') {
    window.dispatchEvent(
      new CustomEvent(ACTIVE_SYSTEM_CHANGED_EVENT, {
        detail: { systemId: id, systemName: resolvedName },
      })
    );
  }
}
