import React from 'react';
import { RefreshCw } from 'lucide-react';

export const PageLoader: React.FC = () => (
  <div className="flex items-center justify-center py-20 text-text-secondary">
    <div className="flex flex-col items-center gap-2">
      <RefreshCw className="w-6 h-6 animate-spin text-[var(--action)]" />
      <span className="text-xs font-mono">Loading...</span>
    </div>
  </div>
);
