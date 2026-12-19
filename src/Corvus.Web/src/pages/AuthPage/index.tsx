import React, { useState } from 'react';
import { api, type AuthStatus } from '../../api/client';
import { Lock, User, UserPlus, LogIn, AlertCircle, CheckCircle2, Info, Eye, EyeOff } from 'lucide-react';
import { useI18n } from '../../i18n';
import { LanguageSwitch } from '../../components/LanguageSwitch';
import { Button } from '../../components/ui/Button';
import { isPasswordTooShort } from '../../utils/passwordPolicy';

interface AuthPageProps {
  authStatus: AuthStatus;
  onAuthSuccess: (isNewRegistration: boolean) => void;
}

export const AuthPage: React.FC<AuthPageProps> = ({ authStatus, onAuthSuccess }) => {
  const { t } = useI18n();
  const isFirstSetup = !authStatus.hasUsers;
  const [isRegisterMode, setIsRegisterMode] = useState<boolean>(isFirstSetup);
  const [showPassword, setShowPassword] = useState(false);
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [successMsg, setSuccessMsg] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSuccessMsg(null);

    const cleanUser = username.trim();
    if (!cleanUser || !password) {
      setError(t('auth.credentialsRequired'));
      return;
    }

    if (cleanUser.length < 3) {
      setError(t('auth.usernameTooShort'));
      return;
    }

    if (isPasswordTooShort(password)) {
      setError(t('auth.passwordTooShort'));
      return;
    }

    if (isRegisterMode && password !== confirmPassword) {
      setError(t('auth.passwordsDontMatch'));
      return;
    }

    setLoading(true);

    try {
      if (isRegisterMode) {
        await api.register({ username: cleanUser, password });
        setSuccessMsg(t('auth.registrationSuccess'));
        setTimeout(() => {
          onAuthSuccess(true);
        }, 600);
      } else {
        await api.login({ username: cleanUser, password });
        onAuthSuccess(false);
      }
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : t('auth.actionFailed'));
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="h-dvh bg-bg-canvas text-text-primary flex flex-col items-center px-4 pt-16 pb-6 sm:px-6 select-none overflow-y-auto relative animate-rv">
      <div className="absolute top-4 right-4 z-10">
        <LanguageSwitch variant="compact" />
      </div>

      <div className="w-full max-w-md card p-6 sm:p-8 border border-white/10 shadow-2xl my-auto">
        {/* Brand Header */}
        <div className="flex flex-col items-center mb-6">
          <img
            src="/logo_transparent.png"
            alt="Corvus"
            className="w-14 h-14 object-contain mb-2.5"
            onError={(e) => {
              (e.target as HTMLElement).style.display = 'none';
            }}
          />
          <h1 className="text-2xl font-bold tracking-tight text-text-primary">Corvus</h1>
          <p className="text-[11px] text-text-secondary tracking-widest font-mono uppercase mt-0.5">
            {isFirstSetup && isRegisterMode ? t('auth.brandSubtitleSetup') : t('auth.brandSubtitleMain')}
          </p>
        </div>

        {/* Tab Selection */}
        {!isFirstSetup && authStatus.registrationEnabled && (
          <div className="glass rounded-[19px] p-[3px] grid grid-cols-2 mb-5">
            <button
              type="button"
              onClick={() => { setIsRegisterMode(false); setError(null); }}
              className={`py-1.5 text-xs font-semibold rounded-[16px] transition-all flex items-center justify-center gap-1.5 cursor-pointer ${
                !isRegisterMode
                  ? 'bg-cloud-200 text-bg-active shadow-xs'
                  : 'text-text-secondary hover:text-text-primary'
              }`}
            >
              <LogIn className="w-3.5 h-3.5" />
              <span>{t('auth.tabLogin')}</span>
            </button>
            <button
              type="button"
              onClick={() => { setIsRegisterMode(true); setError(null); }}
              className={`py-1.5 text-xs font-semibold rounded-[16px] transition-all flex items-center justify-center gap-1.5 cursor-pointer ${
                isRegisterMode
                  ? 'bg-cloud-200 text-bg-active shadow-xs'
                  : 'text-text-secondary hover:text-text-primary'
              }`}
            >
              <UserPlus className="w-3.5 h-3.5" />
              <span>{t('auth.tabRegister')}</span>
            </button>
          </div>
        )}

        {/* Bildirimler */}
        {error && (
          <div className="mb-4 p-3 rounded-[12px] bg-status-down/15 border border-status-down/30 text-status-down text-xs flex items-center gap-2">
            <AlertCircle className="w-4 h-4 shrink-0" />
            <span>{error}</span>
          </div>
        )}

        {successMsg && (
          <div className="mb-4 p-3 rounded-[12px] bg-status-up/15 border border-status-up/30 text-status-up text-xs flex items-center gap-2">
            <CheckCircle2 className="w-4 h-4 shrink-0" />
            <span>{successMsg}</span>
          </div>
        )}

        {/* Form */}
        <form onSubmit={handleSubmit} className="space-y-3.5">
          <div>
            <label className="block text-[11px] font-semibold text-text-secondary mb-1.5 tracking-wider uppercase font-mono">
              {t('auth.usernameLabel')}
            </label>
            <div className="relative">
              <div className="absolute inset-y-0 left-0 pl-3.5 flex items-center pointer-events-none text-text-secondary">
                <User className="w-4 h-4" />
              </div>
              <input
                type="text"
                required
                autoFocus
                autoComplete="username"
                value={username}
                onChange={(e) => setUsername(e.target.value)}
                placeholder={t('auth.usernamePlaceholder')}
                className="w-full pl-10 pr-4 py-2.5 bg-white/[0.04] border border-white/10 rounded-[12px] text-xs text-text-primary placeholder:text-text-secondary/40 focus:outline-none focus:border-cloud-200 transition-colors"
              />
            </div>
          </div>

          <div>
            <label className="block text-[11px] font-semibold text-text-secondary mb-1.5 tracking-wider uppercase font-mono">
              {t('auth.passwordLabel')}
            </label>
            <div className="relative">
              <div className="absolute inset-y-0 left-0 pl-3.5 flex items-center pointer-events-none text-text-secondary">
                <Lock className="w-4 h-4" />
              </div>
              <input
                type={showPassword ? 'text' : 'password'}
                required
                autoComplete={isRegisterMode ? 'new-password' : 'current-password'}
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                placeholder="••••••••"
                className="w-full pl-10 pr-10 py-2.5 bg-white/[0.04] border border-white/10 rounded-[12px] text-xs text-text-primary placeholder:text-text-secondary/40 focus:outline-none focus:border-cloud-200 transition-colors"
              />
              <button
                type="button"
                onClick={() => setShowPassword(!showPassword)}
                className="absolute inset-y-0 right-0 pr-3 flex items-center text-text-secondary hover:text-text-primary transition-colors focus:outline-none cursor-pointer"
                tabIndex={-1}
              >
                {showPassword ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
              </button>
            </div>
          </div>

          {isRegisterMode && (
            <div>
              <label className="block text-[11px] font-semibold text-text-secondary mb-1.5 tracking-wider uppercase font-mono">
                {t('auth.confirmPasswordLabel')}
              </label>
              <div className="relative">
                <div className="absolute inset-y-0 left-0 pl-3.5 flex items-center pointer-events-none text-text-secondary">
                  <Lock className="w-4 h-4" />
                </div>
                <input
                  type={showPassword ? 'text' : 'password'}
                  required
                  autoComplete="new-password"
                  value={confirmPassword}
                  onChange={(e) => setConfirmPassword(e.target.value)}
                  placeholder="••••••••"
                  className="w-full pl-10 pr-10 py-2.5 bg-white/[0.04] border border-white/10 rounded-[12px] text-xs text-text-primary placeholder:text-text-secondary/40 focus:outline-none focus:border-cloud-200 transition-colors"
                />
                <button
                  type="button"
                  onClick={() => setShowPassword(!showPassword)}
                  className="absolute inset-y-0 right-0 pr-3 flex items-center text-text-secondary hover:text-text-primary transition-colors focus:outline-none cursor-pointer"
                  tabIndex={-1}
                >
                  {showPassword ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
                </button>
              </div>
            </div>
          )}

          <div className="pt-2">
            <Button
              type="submit"
              variant="primary"
              disabled={loading}
              className="w-full h-[40px] text-xs"
              icon={isRegisterMode ? <UserPlus className="w-4 h-4" /> : <LogIn className="w-4 h-4" />}
            >
              {loading ? t('common.loading') : isRegisterMode ? t('auth.registerBtn') : t('auth.loginBtn')}
            </Button>
          </div>
        </form>

        {/* First Setup: Optional toggle to Login using ENV credentials */}
        {isFirstSetup && (
          <div className="mt-4 text-center">
            <button
              type="button"
              onClick={() => {
                setIsRegisterMode(!isRegisterMode);
                setError(null);
              }}
              className="text-xs text-text-secondary hover:text-text-primary transition-colors cursor-pointer underline decoration-dotted"
            >
              {isRegisterMode ? t('auth.envLoginSwitch') : t('auth.envRegisterSwitch')}
            </button>
          </div>
        )}

        {/* Footer note */}
        {(isFirstSetup || !authStatus.registrationEnabled) && (
          <div className="mt-5 pt-3.5 border-t border-white/10 text-center">
            <p className="text-[11px] text-text-secondary/80 font-mono flex items-center justify-center gap-1.5">
              {isFirstSetup ? (
                <>
                  <Info className="w-3.5 h-3.5 text-text-secondary shrink-0" />
                  <span>{t('auth.firstUserHint')}</span>
                </>
              ) : (
                <>
                  <Lock className="w-3.5 h-3.5 text-text-secondary shrink-0" />
                  <span>{t('auth.regDisabledHint')}</span>
                </>
              )}
            </p>
          </div>
        )}
      </div>
    </div>
  );
};
