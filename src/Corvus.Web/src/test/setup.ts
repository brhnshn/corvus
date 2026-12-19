import '@testing-library/jest-dom';
import { registerDictionary } from '../i18n/dictionaries';
import { en } from '../i18n/en';
import { tr } from '../i18n/tr';

registerDictionary('en', en);
registerDictionary('tr', tr);

// JSDOM mock for window.matchMedia
Object.defineProperty(window, 'matchMedia', {
  writable: true,
  value: (query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addListener: () => {},
    removeListener: () => {},
    addEventListener: () => {},
    removeEventListener: () => {},
    dispatchEvent: () => false,
  }),
});
