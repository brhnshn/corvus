import type { KeyboardEvent } from 'react';

export function navigateTabs(event: KeyboardEvent<HTMLDivElement>) {
  if (event.altKey || event.ctrlKey || event.metaKey || event.defaultPrevented) return;
  const tabs = Array.from(event.currentTarget.querySelectorAll<HTMLButtonElement>(':scope > button[role="tab"]:enabled'));
  const index = tabs.findIndex(tab => tab === event.target);
  if (index < 0) return;
  let next: number;
  switch (event.key) {
    case 'ArrowLeft': next = (index + tabs.length - 1) % tabs.length; break;
    case 'ArrowRight': next = (index + 1) % tabs.length; break;
    case 'Home': next = 0; break;
    case 'End': next = tabs.length - 1; break;
    default: return;
  }
  event.preventDefault();
  tabs[next].focus();
  if (next !== index) tabs[next].click();
}
