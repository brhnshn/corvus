import { settingsApi } from './api/settings'
import type { Language } from './i18n/types'
import { loadingDictionary } from './i18n/dictionaries'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import './panel.css'
import './kuzgun/index.css'
import App from './App.tsx'
import { I18nProvider } from './i18n'
import { ToastProvider } from './components/ui/Toast'

// Vite yeni sürüm yayınlandığında eski chunk hash'lerinin 404 vermesini engellemek için otomatik yenileme
window.addEventListener('vite:preloadError', (event) => {
  // Preserve the mounted page during a language switch. Let the importer catch
  // the failure so the user can retry without losing form or terminal state.
  if (loadingDictionary()) return;
  event.preventDefault();
  window.location.reload();
});

// Save committed choices in order even when the first HTTP request is slower.
let saving = Promise.resolve();
function saveLanguage(language: Language) {
  saving = saving.then(async () => {
    await settingsApi.updateSettings({ system_language: language });
  }).catch(() => {});
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <I18nProvider onChange={saveLanguage}>
      <ToastProvider>
        <App />
      </ToastProvider>
    </I18nProvider>
  </StrictMode>,
)
