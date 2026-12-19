import { useEffect, useState } from 'react';

function storedPreference() {
  try { return sessionStorage.getItem('setupStill') === '1'; }
  catch { return false; }
}

const preference = '(prefers-reduced-motion: reduce)';
export function useMotion() {
  const [still, setStill] = useState(() => window.matchMedia?.(preference).matches || storedPreference());
  useEffect(() => {
    const media = window.matchMedia?.(preference);
    const update = () => setStill(Boolean(media?.matches) || storedPreference());
    media?.addEventListener?.('change', update);
    return () => media?.removeEventListener?.('change', update);
  }, []);
  return { still, toggle: () => {
    try { sessionStorage.setItem('setupStill', still ? '0' : '1'); }
    catch { /* Keep the in-memory choice when storage is unavailable. */ }
    setStill(!still);
  }};
}
