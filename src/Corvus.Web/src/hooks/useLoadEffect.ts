import { useEffect } from 'react';

type LoadResult = void | Promise<unknown> | (() => void);

/**
 * Bir yükleyici (loader) fonksiyonunu, kimliği (useCallback bağımlılıkları) değiştiğinde
 * senkronize eder: mount'ta ve yükleyici bağımlılıkları değiştiğinde çağrılır.
 * Yükleyici bir temizleme fonksiyonu döndürürse unmount/yeniden çalıştırmada çağrılır.
 *
 * Yükleyici daima `useCallback` ile bağımlılıkları doğru verilerek sarılmalıdır.
 */
export function useLoadEffect(load: () => LoadResult, refreshable = false): void {
  usePageRefresh(refreshable ? load : undefined);
  useEffect(() => {
    const result = load();
    return typeof result === 'function' ? result : undefined;
  }, [load]);
}

// Only opt in read-only page loaders. Editing a form must survive header refresh.
const readers = new Set<() => LoadResult>();

export function usePageRefresh(load?: () => LoadResult) {
  useEffect(() => {
    if (!load) return;
    readers.add(load);
    return () => { readers.delete(load); };
  }, [load]);
}

export async function refreshVisibleData() {
  await Promise.all(Array.from(readers, load => load()));
}
