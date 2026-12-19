import { navigateTabs } from './tabNavigation';
import React from 'react';

export interface SegmentOption<T extends string | number> {
  value: T;
  label: React.ReactNode;
  icon?: React.ReactNode;
}

export interface SegmentProps<T extends string | number> {
  options: SegmentOption<T>[];
  value: T;
  onChange: (value: T) => void;
  className?: string;
  size?: 'default' | 'sm';
}

export function Segment<T extends string | number>({
  options,
  value,
  onChange,
  className = '',
  size = 'default',
}: SegmentProps<T>) {
  const heightClass = size === 'sm' ? 'h-7 text-xs px-2.5' : 'h-8 text-xs px-3.5';

  return (
    <div
      role="tablist" onKeyDown={navigateTabs}
      className={`inline-flex items-center p-1 rounded-[var(--radius-md)] border max-w-full border-[var(--border-hairline)] bg-[var(--bg-subtle)] gap-1 select-none overflow-x-auto scrollbar-none ${className}`}
    >
      {options.map((opt, index) => {
        const isSelected = opt.value === value;
        return (
          <button
            key={opt.value}
            role="tab"
            tabIndex={isSelected || (index === 0 && !options.some(o => o.value === value)) ? 0 : -1}
            aria-selected={isSelected}
            type="button"
            onClick={() => onChange(opt.value)}
            className={`
              flex items-center justify-center gap-1.5 rounded-[var(--radius-sm)] font-semibold whitespace-nowrap cursor-pointer transition-[background-color,color,transform] duration-200 max-md:min-h-11 max-md:min-w-11
              ${heightClass}
              ${
                isSelected
                  ? 'bg-[var(--action)] text-[var(--on-action)] shadow-xs'
                  : 'text-[var(--text-secondary)] hover:text-[var(--text-primary)] hover:bg-[var(--bg-hover)]'
              }
            `}
          >
            {opt.icon && <span className="[&>svg]:w-3.5 [&>svg]:h-3.5 shrink-0">{opt.icon}</span>}
            <span>{opt.label}</span>
          </button>
        );
      })}
    </div>
  );
}
