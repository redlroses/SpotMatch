import { Component, type ErrorInfo, type ReactNode } from 'react';

interface ErrorBoundaryProps {
  children: ReactNode;
}

interface ErrorBoundaryState {
  hasError: boolean;
  error: Error | null;
  errorInfo: ErrorInfo | null;
}

export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  public state: ErrorBoundaryState = {
    hasError: false,
    error: null,
    errorInfo: null,
  };

  public static getDerivedStateFromError(error: Error): Partial<ErrorBoundaryState> {
    return { hasError: true, error };
  }

  public componentDidCatch(_error: Error, errorInfo: ErrorInfo): void {
    this.setState({ errorInfo });
  }

  public render(): ReactNode {
    if (!this.state.hasError) {
      return this.props.children;
    }

    return (
      <main className="flex min-h-[var(--sm-viewport-height)] flex-col items-center justify-center bg-[var(--sm-bg)] p-6 text-center text-[var(--sm-text)]">
        <div className="w-full max-w-md rounded-3xl border border-rose-500/30 bg-[var(--sm-surface)] p-6 shadow-xl">
          <div className="text-4xl" aria-hidden="true">⚠️</div>
          <h1 className="mt-3 text-xl font-bold text-rose-300">Что-то пошло не так</h1>
          <p className="mt-2 text-xs text-[var(--sm-hint)]">
            Произошла непредвиденная ошибка при отображении интерфейса.
          </p>
          <div className="mt-4 max-h-48 overflow-auto rounded-xl border border-white/10 bg-black/40 p-3 text-left font-mono text-[11px] text-rose-200">
            <div className="break-words font-semibold">{this.state.error?.toString()}</div>
            {this.state.errorInfo?.componentStack && (
              <details className="mt-2 text-[var(--sm-hint)]">
                <summary className="cursor-pointer select-none">Стек компонентов</summary>
                <pre className="mt-1 whitespace-pre-wrap">{this.state.errorInfo.componentStack}</pre>
              </details>
            )}
          </div>
          <button
            type="button"
            onClick={() => window.location.reload()}
            className="mt-5 w-full rounded-xl bg-[var(--sm-accent)] px-4 py-3 text-sm font-semibold text-[var(--sm-accent-text)] transition hover:opacity-90"
          >
            Перезагрузить страницу
          </button>
        </div>
      </main>
    );
  }
}
