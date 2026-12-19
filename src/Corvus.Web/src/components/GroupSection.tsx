import React, { useState } from 'react';
import { 
  ChevronDown, 
  Pencil, 
  Check, 
  X, 
  Layers
} from 'lucide-react';
import { useI18n } from '../i18n';

interface GroupSectionProps {
  title: string;
  count: number;
  isCollapsed: boolean;
  onToggleCollapse: () => void;
  onRenameGroup?: (newName: string) => Promise<void> | void;
  isDragOver: boolean;
  onDragOver: (e: React.DragEvent) => void;
  onDragLeave: () => void;
  onDrop: (e: React.DragEvent) => void;
  headerActions?: React.ReactNode;
  children: React.ReactNode;
}

export const GroupSection: React.FC<GroupSectionProps> = ({
  title,
  count,
  isCollapsed,
  onToggleCollapse,
  onRenameGroup,
  isDragOver,
  onDragOver,
  onDragLeave,
  onDrop,
  headerActions,
  children
}) => {
  const { t } = useI18n();
  const [isEditing, setIsEditing] = useState(false);
  const [editValue, setEditValue] = useState(title);
  const [saving, setSaving] = useState(false);

  const handleStartEdit = (e: React.MouseEvent) => {
    e.stopPropagation();
    setEditValue(title);
    setIsEditing(true);
  };

  const handleSaveEdit = async (e?: React.FormEvent) => {
    if (e) e.preventDefault();
    if (!editValue.trim() || editValue.trim() === title) {
      setIsEditing(false);
      return;
    }
    setSaving(true);
    try {
      if (onRenameGroup) {
        await onRenameGroup(editValue.trim());
      }
      setIsEditing(false);
    } catch (err) {
      console.error('Grup adı güncellenemedi:', err);
    } finally {
      setSaving(false);
    }
  };

  const handleCancelEdit = (e?: React.MouseEvent) => {
    if (e) e.stopPropagation();
    setIsEditing(false);
    setEditValue(title);
  };

  return (
    <div
      onDragOver={onDragOver}
      onDragLeave={onDragLeave}
      onDrop={onDrop}
      className={`space-y-3 p-3 rounded-2xl transition-all duration-200 ${
        isDragOver
          ? 'border-2 border-dashed border-[var(--action)] bg-[var(--action)]/10 shadow-lg shadow-[var(--action)]/10'
          : 'border border-transparent'
      }`}
    >
      {/* Group Header Bar */}
      <div 
        onClick={onToggleCollapse}
        className="surface flex items-center justify-between px-3 py-2 rounded-[16px] border border-white/10 hover:bg-white/[0.10] cursor-pointer transition-colors group select-none font-mono text-xs font-semibold uppercase tracking-[0.8px] text-text-secondary"
      >
        <div className="flex items-center gap-2.5 min-w-0">
          <button
            type="button"
            className="p-1 rounded text-text-secondary hover:text-text-primary transition-transform duration-200"
            title={isCollapsed ? t('common.expand') : t('common.collapse')}
            aria-label={isCollapsed ? t('common.expand') : t('common.collapse')}
          >
            <ChevronDown className={`w-4 h-4 transition-transform duration-200 ${isCollapsed ? '-rotate-90' : 'rotate-0'}`} />
          </button>

          {isEditing ? (
            <form onSubmit={handleSaveEdit} className="flex items-center gap-1.5" onClick={(e) => e.stopPropagation()}>
              <input
                type="text"
                value={editValue}
                onChange={(e) => setEditValue(e.target.value)}
                autoFocus
                className="px-2 py-0.5 bg-white/[0.04] border border-white/20 rounded-lg text-xs font-mono text-white focus:outline-none focus:border-white/40"
                placeholder={t('groups.newGroupName')}
              />
              <button
                type="submit"
                disabled={saving}
                className="p-1 rounded-lg bg-white text-black hover:bg-white/90 cursor-pointer shadow-xs"
                title={t('common.save')}
              >
                <Check className="w-3 h-3" />
              </button>
              <button
                type="button"
                onClick={handleCancelEdit}
                className="p-1 rounded-lg bg-white/[0.05] border border-white/10 hover:bg-white/[0.1] text-white/70 cursor-pointer"
                title={t('common.cancel')}
              >
                <X className="w-3 h-3" />
              </button>
            </form>
          ) : (
            <div className="flex items-center gap-2 min-w-0">
              <h2 className="text-xs font-semibold uppercase tracking-[0.8px] text-text-primary font-mono flex items-center gap-2 truncate">
                <Layers className="w-3.5 h-3.5 text-text-secondary shrink-0" />
                <span className="truncate">{title}</span>
              </h2>

              <span className="not-italic text-[11px] px-2 py-0.5 rounded-[10px] bg-white/10 text-text-secondary font-mono">
                {count}
              </span>

              {onRenameGroup && (
                <button
                  type="button"
                  onClick={handleStartEdit}
                  className="opacity-0 group-hover:opacity-100 p-1 text-text-secondary hover:text-[var(--action)] transition-opacity cursor-pointer"
                  title={t('groups.rename')}
                >
                  <Pencil className="w-3 h-3" />
                </button>
              )}
            </div>
          )}
        </div>

        {/* Right side: header actions & drag badge */}
        <div className="flex items-center gap-2" onClick={(e) => e.stopPropagation()}>
          {headerActions}
          {isDragOver && (
            <span className="text-[11px] text-[var(--action)] font-mono font-medium animate-pulse px-2 py-0.5 rounded bg-[var(--action)]/20 border border-[var(--action)]/40">
              {t('groups.dropHere')}
            </span>
          )}
        </div>
      </div>

      {/* Group Items Grid / Content */}
      {!isCollapsed && (
        <div className="transition-all duration-200">
          {children}
        </div>
      )}
    </div>
  );
};
