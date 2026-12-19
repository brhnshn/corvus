import React from 'react';

export interface FilterChipProps {
  label: string;
  count?: number;
  selected?: boolean;
  dotColor?: string;
  onClick: () => void;
  className?: string;
}

export const FilterChip: React.FC<FilterChipProps> = ({
  label,
  count,
  selected = false,
  dotColor,
  onClick,
  className = '',
}) => {
  return (
    <button
      type="button"
      aria-pressed={selected}
      onClick={onClick}
      className={`
        shrink-0 min-h-[30px] max-md:min-h-11 px-3 rounded-full border text-xs font-medium inline-flex items-center gap-2 select-none cursor-pointer transition-[transform,background-color,border-color,color] duration-200
        ${
          selected
            ? 'bg-[var(--action)] text-[var(--on-action)] border-transparent font-semibold shadow-xs'
            : 'bg-[var(--bg-subtle)] text-[var(--text-primary)] border-[var(--border-strong)] hover:bg-[var(--bg-hover)]'
        }
        ${className}
      `}
    >
      {dotColor && (
        <span
          className="w-2 h-2 rounded-full shrink-0"
          style={{ backgroundColor: dotColor }}
        />
      )}
      <span>{label}</span>
      {count !== undefined && (
        <span
          className={`text-[11px] not-italic ${
            selected ? 'text-current font-bold' : 'text-[var(--text-muted)]'
          }`}
        >
          {count}
        </span>
      )}
    </button>
  );
};
