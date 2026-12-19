import { useState, useRef, useCallback, useEffect } from 'react';
import type { PageId } from '../Sidebar';

export function useNavPills(currentPage: PageId, sidebarWidth: number) {
  const [hoverPill, setHoverPill] = useState<{ top: number; opacity: number }>({ top: 0, opacity: 0 });
  const [activePill, setActivePill] = useState<{ top: number; opacity: number }>({ top: 0, opacity: 0 });
  const navRef = useRef<HTMLElement>(null);

  // Update active pill position when currentPage changes
  const updateActivePill = useCallback(() => {
    if (!navRef.current) return;
    const activeBtn = navRef.current.querySelector<HTMLButtonElement>(`button[data-nav="${currentPage}"]`);
    const top = activeBtn?.offsetTop ?? 0;
    const opacity = activeBtn?.offsetHeight ? 1 : 0;
    const nav = navRef.current;
    if (activeBtn && nav.clientHeight) {
      const bottom = top + activeBtn.offsetHeight;
      if (top < nav.scrollTop) nav.scrollTop = top;
      else if (bottom > nav.scrollTop + nav.clientHeight) nav.scrollTop = bottom - nav.clientHeight;
    }
    setActivePill(prev => prev.top === top && prev.opacity === opacity ? prev : { top, opacity });
  }, [currentPage]);

  useEffect(() => {
    updateActivePill();
    // The sidebar may start hidden and become visible without a route change.
    const nav = navRef.current;
    if (!nav || typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(updateActivePill);
    observer.observe(nav);
    return () => observer.disconnect();
  }, [updateActivePill, sidebarWidth]);

  const handleMouseEnterButton = (e: React.MouseEvent<HTMLButtonElement>) => {
    const top = e.currentTarget.offsetTop;
    setHoverPill({ top, opacity: 1 });
  };

  const handleMouseLeaveNav = () => {
    setHoverPill((prev) => ({ ...prev, opacity: 0 }));
  };

  return {
    navRef,
    hoverPill,
    activePill,
    handleMouseEnterButton,
    handleMouseLeaveNav,
  };
}
