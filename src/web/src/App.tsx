import { useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useAuth } from './hooks/useAuth';
import { apiClient, extractApiError } from './api/client';
import { extractJoinCode } from './lib/inviteLink';
import { getTelegramWebApp } from './lib/telegram';
import { AuthScreen } from './components/AuthScreen';
import { BoardsView } from './components/BoardsView';
import { BoardWorkspace } from './components/BoardWorkspace';
import { ErrorBoundary } from './components/ErrorBoundary';

export function App() {
  const { user, isLoading } = useAuth();
  const queryClient = useQueryClient();
  const [selectedBoardId, setSelectedBoardId] = useState<string | null>(null);
  const [deepLinkError, setDeepLinkError] = useState<string | null>(null);
  const deepLinkHandledRef = useRef(false);

  useEffect(() => {
    if (!user || deepLinkHandledRef.current) {
      return;
    }

    const search = typeof window !== 'undefined' ? window.location.search : '';
    const startParam = getTelegramWebApp()?.initDataUnsafe?.start_param;
    const joinCode = extractJoinCode(startParam, search);

    if (!joinCode) {
      return;
    }

    deepLinkHandledRef.current = true;

    if (typeof window !== 'undefined' && search.includes('join=')) {
      const url = new URL(window.location.href);
      url.searchParams.delete('join');
      window.history.replaceState({}, '', url.toString());
    }

    void (async () => {
      try {
        const response = await apiClient.POST('/api/boards/join', {
          body: { inviteCode: joinCode },
        });
        if (response.error || !response.data) {
          setDeepLinkError(
            extractApiError(response.error, `Не удалось войти по коду ${joinCode}.`),
          );
          return;
        }
        setDeepLinkError(null);
        await queryClient.invalidateQueries({ queryKey: ['boards'] });
        setSelectedBoardId(response.data.id);
      } catch (err: unknown) {
        setDeepLinkError(
          err instanceof Error ? err.message : `Ошибка входа по коду ${joinCode}.`,
        );
      }
    })();
  }, [user, queryClient]);

  if (isLoading || !user) {
    return (
      <ErrorBoundary>
        <AuthScreen />
      </ErrorBoundary>
    );
  }

  if (selectedBoardId) {
    return (
      <ErrorBoundary>
        <BoardWorkspace
          boardId={selectedBoardId}
          onBack={() => setSelectedBoardId(null)}
        />
      </ErrorBoundary>
    );
  }

  return (
    <ErrorBoundary>
      {deepLinkError && (
        <div
          role="alert"
          className="mx-auto mt-3 flex max-w-2xl items-center justify-between rounded-xl border border-rose-500/30 bg-rose-500/15 px-4 py-2.5 text-xs text-rose-200"
        >
          <span>{deepLinkError}</span>
          <button
            type="button"
            onClick={() => setDeepLinkError(null)}
            className="ml-3 font-bold"
          >
            ✕
          </button>
        </div>
      )}
      <BoardsView onSelectBoard={(boardId) => setSelectedBoardId(boardId)} />
    </ErrorBoundary>
  );
}
