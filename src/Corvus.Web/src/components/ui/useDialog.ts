import { useId, useLayoutEffect, useRef } from 'react';

const stack: HTMLElement[] = [];
let locks: Array<[HTMLElement, string]> = [];

export function useDialog<T extends HTMLElement>(open: boolean, onClose: () => void) {
  const ref = useRef<T>(null);
  const titleId = useId();
  const close = useRef(onClose);
  useLayoutEffect(() => { close.current = onClose; }, [onClose]);

  useLayoutEffect(() => {
    const node = ref.current;
    if (!open || !node) return;
    const prior = document.activeElement;
    if (!stack.length) {
      locks = [document.body, ...Array.from(document.querySelectorAll<HTMLElement>('.page-body'))]
        .map(el => [el, el.style.overflow]);
      locks.forEach(([el]) => { el.style.overflow = 'hidden'; });
    }
    stack.push(node);
    const visible = (element: HTMLElement) => {
      for (let el: HTMLElement | null = element; el; el = el.parentElement) {
        const style = getComputedStyle(el);
        if (style.display === 'none' || style.visibility === 'hidden') return false;
        if (el === node) break;
      }
      return true;
    };
    const focusable = () => Array.from(node.querySelectorAll<HTMLElement>(
      'button, [href], input, select, textarea, [tabindex]'
    )).filter(el => el.tabIndex >= 0 && !el.matches(':disabled') && !el.closest('[hidden],[inert]') && visible(el));
    if (!node.contains(document.activeElement)) (focusable()[0] ?? node).focus({ preventScroll: true });

    const onKey = (event: KeyboardEvent) => {
      if (stack.at(-1) !== node || event.defaultPrevented) return;
      if (event.key === 'Escape') {
        event.preventDefault();
        close.current();
      }
      if (event.key !== 'Tab') return;
      const controls = focusable();
      const index = controls.indexOf(document.activeElement as HTMLElement);
      if (index < 0 || (event.shiftKey ? index === 0 : index === controls.length - 1)) {
        event.preventDefault();
        ((event.shiftKey ? controls.at(-1) : controls[0]) ?? node).focus();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
      const top = stack.at(-1) === node;
      stack.splice(stack.indexOf(node), 1);
      if (!stack.length) {
        locks.forEach(([el, value]) => { el.style.overflow = value; });
        locks = [];
      }
      if (top && prior instanceof HTMLElement && prior.isConnected) prior.focus({ preventScroll: true });
    };
  }, [open]);
  return { ref, titleId };
}
