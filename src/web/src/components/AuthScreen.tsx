import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useAuth } from '../hooks/useAuth';

export function AuthScreen() {
  const { isLoading, isTma, error, retryInit, loginWithTelegramWidget, loginDev } = useAuth();
  const [telegramId, setTelegramId] = useState('100100');
  const [firstName, setFirstName] = useState('Alex');
  const [username, setUsername] = useState('alex_dev');
  const [submitting, setSubmitting] = useState(false);
  const [localError, setLocalError] = useState<string | null>(null);
  const widgetContainerRef = useRef<HTMLDivElement | null>(null);
  const botUsername = import.meta.env.VITE_TELEGRAM_BOT_USERNAME as string | undefined;

  useEffect(() => {
    if (isTma || !botUsername || !widgetContainerRef.current) {
      return;
    }

    window.onTelegramAuth = (user) => {
      void loginWithTelegramWidget(user).catch((err: unknown) => {
        setLocalError(err instanceof Error ? err.message : 'Ошибка Telegram Login.');
      });
    };

    const container = widgetContainerRef.current;
    container.innerHTML = '';
    const script = document.createElement('script');
    script.async = true;
    script.src = 'https://telegram.org/js/telegram-widget.js?22';
    script.setAttribute('data-telegram-login', botUsername);
    script.setAttribute('data-size', 'large');
    script.setAttribute('data-radius', '12');
    script.setAttribute('data-onauth', 'onTelegramAuth(user)');
    script.setAttribute('data-request-access', 'write');
    container.appendChild(script);

    return () => {
      delete window.onTelegramAuth;
      container.innerHTML = '';
    };
  }, [botUsername, isTma, loginWithTelegramWidget]);

  async function handleDevSubmit(e: FormEvent) {
    e.preventDefault();
    setLocalError(null);
    const parsedId = Number.parseInt(telegramId.trim(), 10);
    if (!Number.isFinite(parsedId) || parsedId <= 0 || firstName.trim().length === 0) {
      setLocalError('Введите положительный Telegram ID и имя.');
      return;
    }

    setSubmitting(true);
    try {
      await loginDev(parsedId, firstName.trim(), username.trim() || undefined);
    } catch (err) {
      setLocalError(err instanceof Error ? err.message : 'Ошибка входа.');
    } finally {
      setSubmitting(false);
    }
  }

  if (isLoading) {
    return (
      <main className="min-h-[var(--sm-viewport-height)] flex flex-col items-center justify-center p-6">
        <div className="h-10 w-10 animate-spin rounded-full border-4 border-indigo-500 border-t-transparent" />
        <p className="mt-4 text-sm text-[var(--sm-hint)]">Подключаем SpotMatch...</p>
      </main>
    );
  }

  if (isTma) {
    return (
      <main className="min-h-[var(--sm-viewport-height)] flex flex-col items-center justify-center p-6 text-center">
        <h1 className="text-2xl font-bold tracking-tight">SpotMatch</h1>
        <p className="mt-3 max-w-sm text-sm text-rose-400">
          {error ?? 'Не удалось подтвердить сессию Telegram Mini App.'}
        </p>
        <button
          type="button"
          onClick={retryInit}
          className="mt-5 rounded-xl bg-[var(--sm-accent)] px-5 py-3 text-sm font-semibold text-[var(--sm-accent-text)] shadow-sm transition active:scale-95"
        >
          Повторить вход
        </button>
      </main>
    );
  }

  return (
    <main className="min-h-[var(--sm-viewport-height)] flex items-center justify-center p-4">
      <section className="w-full max-w-md rounded-3xl border border-white/10 bg-[var(--sm-surface)] p-6 shadow-xl">
        <div className="text-center">
          <span className="inline-flex items-center rounded-full bg-indigo-500/15 px-3 py-1 text-xs font-medium text-indigo-300">
            Universal Place Matcher
          </span>
          <h1 className="mt-3 text-3xl font-extrabold tracking-tight">SpotMatch</h1>
          <p className="mt-2 text-sm text-[var(--sm-hint)]">
            Создавайте доски мест для еды, свиданий и путешествий и выбирайте лучшие варианты вместе.
          </p>
        </div>

        {(localError || error) && (
          <div role="alert" className="mt-4 rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-xs text-rose-300">
            {localError || error}
          </div>
        )}

        {botUsername ? (
          <div className="mt-6 flex flex-col items-center">
            <div ref={widgetContainerRef} />
          </div>
        ) : (
          <p className="mt-5 rounded-xl border border-white/10 bg-black/20 px-4 py-3 text-center text-xs text-[var(--sm-hint)]">
            Откройте мини-приложение в Telegram или используйте локальный Dev-вход ниже.
          </p>
        )}

        <form onSubmit={handleDevSubmit} className="mt-6 space-y-3 border-t border-white/10 pt-5">
          <div className="text-xs font-semibold uppercase tracking-wider text-[var(--sm-hint)]">
            Локальный Dev-вход
          </div>
          <div className="grid grid-cols-2 gap-3">
            <label className="block text-xs">
              <span className="text-[var(--sm-hint)]">Telegram ID</span>
              <input
                type="number"
                value={telegramId}
                onChange={(e) => setTelegramId(e.target.value)}
                required
                min={1}
                className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
              />
            </label>
            <label className="block text-xs">
              <span className="text-[var(--sm-hint)]">Имя</span>
              <input
                type="text"
                value={firstName}
                onChange={(e) => setFirstName(e.target.value)}
                required
                className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
              />
            </label>
          </div>
          <label className="block text-xs">
            <span className="text-[var(--sm-hint)]">Username (опционально)</span>
            <input
              type="text"
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
            />
          </label>
          <button
            type="submit"
            disabled={submitting}
            className="w-full rounded-xl bg-[var(--sm-accent)] px-4 py-3 text-sm font-semibold text-[var(--sm-accent-text)] transition hover:opacity-90 disabled:opacity-50"
          >
            {submitting ? 'Входим...' : 'Войти в SpotMatch'}
          </button>
        </form>
      </section>
    </main>
  );
}
