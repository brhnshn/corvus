import React from 'react';
import { Search, X } from 'lucide-react';
import { useI18n } from '../../i18n';

export interface SearchInputProps extends Omit<React.InputHTMLAttributes<HTMLInputElement>, 'onChange'> {
  value: string;
  onChange: (value: string) => void;
  placeholder?: string;
  className?: string;
}

export const SearchInput: React.FC<SearchInputProps> = ({
  value,
  onChange,
  placeholder,
  className = '',
  ...props
}) => {
  const { t } = useI18n();
  const effectivePlaceholder = placeholder ?? t('common.search');

  return (
    <div className={`relative flex items-center w-full ${className}`}>
      <Search className="absolute left-3.5 w-4 h-4 text-[var(--text-muted)] pointer-events-none shrink-0" />
      <input
        type="text"
        value={value}
        onChange={(e) => onChange(e.target.value)}
        placeholder={effectivePlaceholder}
        aria-label={effectivePlaceholder}
        className="w-full h-[38px] pl-10 pr-12 rounded-[var(--radius-md)] border border-[var(--border-strong)] bg-[var(--bg-subtle)] text-[var(--text-primary)] placeholder-[var(--text-muted)] text-[13px] outline-none transition-[border-color,background-color] focus:border-[var(--action)] focus:bg-[var(--bg-card)]"
        {...props}
      />
      {value && (
        <button
          type="button"
          onClick={() => onChange('')}
          className="absolute right-0 grid place-items-center size-9 max-md:size-11 rounded-[var(--radius-md)] text-[var(--text-muted)] hover:text-[var(--text-primary)] hover:bg-[var(--bg-hover)] cursor-pointer"
          aria-label={t('common.clearSearch')}
        >
          <X className="w-3.5 h-3.5" />
        </button>
      )}
    </div>
  );
};
