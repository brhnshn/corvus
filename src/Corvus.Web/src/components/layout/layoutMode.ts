import { createContext } from 'react';

export const PanelMode = createContext(false);
export const readLayout = () => {
  try { return localStorage.getItem('corvus_layout') !== 'classic'; }
  catch { return true; }
};
