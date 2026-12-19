import { useCallback, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type BoardDetailDto,
  type MatchCreatedPush,
  type MatchRevokedPush,
  type SpotDto,
  type VoteResultDto,
} from '../api/client';
import { useAuth } from '../hooks/useAuth';
import { useMatchHub } from '../hooks/useMatchHub';
import { SwipeDeckView } from './SwipeDeckView';
import { MatchesAndConsensusView } from './MatchesAndConsensusView';
import { MyListView } from './MyListView';
import { SpotsAndModerationView } from './SpotsAndModerationView';
import { BoardSettingsModal } from './BoardSettingsModal';
import { MatchCelebrationModal } from './MatchCelebrationModal';
import { ErrorBoundary } from './ErrorBoundary';

interface BoardWorkspaceProps {
  boardId: string;
  onBack: () => void;
}

type WorkspaceTab = 'swipe' | 'matches' | 'mylist' | 'spots';

export function BoardWorkspace({ boardId, onBack }: BoardWorkspaceProps) {
  const { user } = useAuth();
  const [activeTab, setActiveTab] = useState<WorkspaceTab>('swipe');
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [celebratingMatch, setCelebratingMatch] = useState<MatchCreatedPush | null>(null);
  const [banner, setBanner] = useState<{ kind: 'error' | 'info'; text: string } | null>(null);

  const boardQuery = useQuery({
    queryKey: ['board', boardId],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}', {
        params: { path: { boardId } },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось загрузить доску.'));
      }
      return response.data;
    },
  });

  const preliminaryRole =
    boardQuery.data?.members.find((m) => m.telegramId === user?.telegramId)?.role ?? 'Member';
  const pendingModerationQuery = useQuery({
    queryKey: ['spots-pending-count', boardId],
    enabled: Boolean(boardQuery.data) && preliminaryRole === 'Admin',
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}/spots', {
        params: {
          path: { boardId },
          query: { status: 'PendingApproval', limit: 50 },
        },
      });
      if (response.error || !response.data) {
        return 0;
      }
      return response.data.items.length;
    },
  });

  const handleHubMatch = useCallback((match: MatchCreatedPush) => {
    setCelebratingMatch((prev) => (prev?.spotId === match.spotId ? prev : match));
  }, []);

  const handleHubMatchRevoked = useCallback((revoked: MatchRevokedPush) => {
    setCelebratingMatch((prev) => (prev?.spotId === revoked.spotId ? null : prev));
  }, []);

  const { status: hubStatus } = useMatchHub({
    boardId,
    enabled: Boolean(boardQuery.data),
    onMatch: handleHubMatch,
    onMatchRevoked: handleHubMatchRevoked,
  });

  const handleVoteMatch = useCallback((spot: SpotDto, result: VoteResultDto) => {
    setCelebratingMatch((prev) =>
      prev?.spotId === spot.id
        ? prev
        : {
            boardId: result.boardId,
            spotId: spot.id,
            spotTitle: spot.title,
            matchedVotesCount: 1,
            matchedAt: result.matchedAt ?? new Date().toISOString(),
            latitude: spot.latitude,
            longitude: spot.longitude,
            searchName: spot.searchName,
            photoUrls: spot.photoUrls,
            thumbUrls: spot.thumbUrls,
          },
    );
  }, []);

  const showError = useCallback((text: string) => {
    setBanner({ kind: 'error', text });
  }, []);

  const showNotice = useCallback((text: string) => {
    setBanner({ kind: 'info', text });
  }, []);

  if (boardQuery.isLoading) {
    return (
      <main className="mx-auto flex min-h-[var(--sm-viewport-height)] max-w-2xl flex-col gap-4 px-4 pt-4">
        <div className="flex items-center justify-between gap-3">
          <div className="h-9 w-20 animate-pulse rounded-xl bg-white/10" />
          <div className="h-6 w-36 animate-pulse rounded bg-white/10" />
          <div className="h-9 w-10 animate-pulse rounded-xl bg-white/10" />
        </div>
        <div className="aspect-[4/3] w-full animate-pulse rounded-3xl bg-white/10" />
      </main>
    );
  }

  if (boardQuery.error || !boardQuery.data) {
    return (
      <main className="min-h-[var(--sm-viewport-height)] flex flex-col items-center justify-center p-6 text-center">
        <p className="text-sm text-rose-300">{boardQuery.error?.message ?? 'Доска недоступна.'}</p>
        <button
          type="button"
          onClick={onBack}
          className="mt-4 rounded-xl bg-white/10 px-4 py-2 text-xs font-semibold"
        >
          ← К списку досок
        </button>
      </main>
    );
  }

  const board: BoardDetailDto = boardQuery.data;
  const myRole = board.members.find((m) => m.telegramId === user?.telegramId)?.role ?? 'Member';
  const isAdmin = myRole === 'Admin';
  const isActive =
    !board.isArchived && (!board.expiresAt || new Date(board.expiresAt).getTime() > Date.now());

  const pendingCount = isAdmin ? (pendingModerationQuery.data ?? 0) : 0;

  return (
    <div className="mx-auto flex min-h-[var(--sm-viewport-height)] max-w-2xl flex-col px-4 pt-3">
      <header className="flex items-center justify-between gap-2 pb-3">
        <button
          type="button"
          onClick={onBack}
          className="rounded-xl border border-white/10 bg-[var(--sm-surface)] px-3 py-2 text-xs font-semibold"
        >
          ← Доски
        </button>

        <div className="flex min-w-0 flex-1 items-center justify-center gap-2 text-center">
          {board.iconUrl && (
            <img
              src={board.iconUrl}
              alt=""
              className="h-7 w-7 shrink-0 rounded-lg object-cover"
            />
          )}
          <div className="min-w-0">
            <h1 className="truncate text-base font-extrabold">{board.name}</h1>
            <p className="text-[11px] text-[var(--sm-hint)]">
              {board.category} ·{' '}
              <span className={hubStatus === 'connected' ? 'text-emerald-400' : 'text-amber-300'}>
                {hubStatus === 'connected' ? 'Live' : hubStatus}
              </span>
            </p>
          </div>
        </div>

        <div className="flex shrink-0 items-center gap-1.5">
          {isAdmin && (
            <span className="rounded-full border border-amber-400/30 bg-amber-500/15 px-2 py-0.5 text-[10px] font-bold text-amber-300">
              Admin
            </span>
          )}
          <button
            type="button"
            onClick={() => setSettingsOpen(true)}
            aria-label="Настройки доски"
            className="rounded-xl border border-white/10 bg-[var(--sm-surface)] px-3 py-2 text-xs font-semibold"
          >
            ⚙
          </button>
        </div>
      </header>

      {banner && (
        <div
          role="alert"
          className={`mb-3 flex items-center justify-between rounded-xl border px-3 py-2 text-xs ${
            banner.kind === 'error'
              ? 'border-rose-500/30 bg-rose-500/15 text-rose-200'
              : 'border-indigo-500/30 bg-indigo-500/15 text-indigo-200'
          }`}
        >
          <span>{banner.text}</span>
          <button type="button" onClick={() => setBanner(null)} className="ml-2 font-bold">
            ✕
          </button>
        </div>
      )}

      <main className="flex flex-1 flex-col pb-4">
        <ErrorBoundary>
          {activeTab === 'swipe' && (
            <SwipeDeckView
              boardId={boardId}
              boardCategory={board.category}
              isActive={isActive}
              onError={showError}
              onVoteMatch={handleVoteMatch}
              onGoToSpots={() => setActiveTab('spots')}
            />
          )}

          {activeTab === 'matches' && (
            <MatchesAndConsensusView
              boardId={boardId}
              boardName={board.name}
              onNotice={showNotice}
            />
          )}

          {activeTab === 'mylist' && (
            <MyListView
              boardId={boardId}
              isActive={isActive}
              onError={showError}
              onNotice={showNotice}
            />
          )}

          {activeTab === 'spots' && (
            <SpotsAndModerationView
              boardId={boardId}
              boardCategory={board.category}
              currentTelegramId={user?.telegramId}
              isAdmin={isAdmin}
              isActive={isActive}
              onError={showError}
              onNotice={showNotice}
            />
          )}
        </ErrorBoundary>
      </main>

      <nav
        aria-label="Разделы доски"
        className="sm-safe-bottom sticky bottom-0 grid grid-cols-4 gap-1.5 border-t border-white/10 bg-[var(--sm-bg)]/95 pt-2 backdrop-blur"
      >
        <button
          type="button"
          onClick={() => setActiveTab('swipe')}
          className={`rounded-xl py-2 text-[11px] font-bold ${
            activeTab === 'swipe'
              ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
              : 'bg-[var(--sm-surface)] text-[var(--sm-hint)]'
          }`}
        >
          <span className="block text-sm leading-none" aria-hidden="true">🃏</span>
          <span className="mt-1 block">Свайпы</span>
        </button>
        <button
          type="button"
          onClick={() => setActiveTab('matches')}
          className={`rounded-xl py-2 text-[11px] font-bold ${
            activeTab === 'matches'
              ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
              : 'bg-[var(--sm-surface)] text-[var(--sm-hint)]'
          }`}
        >
          <span className="block text-sm leading-none" aria-hidden="true">💥</span>
          <span className="mt-1 block">Мэтчи</span>
        </button>
        <button
          type="button"
          onClick={() => setActiveTab('mylist')}
          className={`rounded-xl py-2 text-[11px] font-bold ${
            activeTab === 'mylist'
              ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
              : 'bg-[var(--sm-surface)] text-[var(--sm-hint)]'
          }`}
        >
          <span className="block text-sm leading-none" aria-hidden="true">❤️</span>
          <span className="mt-1 block">Список</span>
        </button>
        <button
          type="button"
          onClick={() => setActiveTab('spots')}
          className={`relative rounded-xl py-2 text-[11px] font-bold ${
            activeTab === 'spots'
              ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
              : 'bg-[var(--sm-surface)] text-[var(--sm-hint)]'
          }`}
        >
          <span className="block text-sm leading-none" aria-hidden="true">📍</span>
          <span className="mt-1 block">Места</span>
          {pendingCount > 0 && (
            <span
              aria-label={`На модерации: ${pendingCount}`}
              className="absolute right-1.5 top-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-rose-500 px-1 text-[10px] font-extrabold text-white"
            >
              {pendingCount > 9 ? '9+' : pendingCount}
            </span>
          )}
        </button>
      </nav>

      {settingsOpen && user && (
        <BoardSettingsModal
          board={board}
          currentTelegramId={user.telegramId}
          isAdmin={isAdmin}
          onClose={() => setSettingsOpen(false)}
          onLeftBoard={onBack}
          onNotice={showNotice}
          onError={showError}
        />
      )}

      {celebratingMatch && (
        <MatchCelebrationModal
          match={celebratingMatch}
          onClose={() => setCelebratingMatch(null)}
        />
      )}
    </div>
  );
}
