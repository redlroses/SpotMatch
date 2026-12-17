import { useCallback, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type BoardDetailDto,
  type MatchCreatedPush,
  type SpotDto,
  type VoteResultDto,
} from '../api/client';
import { useAuth } from '../hooks/useAuth';
import { useMatchHub } from '../hooks/useMatchHub';
import { SwipeDeckView } from './SwipeDeckView';
import { MatchesAndConsensusView } from './MatchesAndConsensusView';
import { SpotsAndModerationView } from './SpotsAndModerationView';
import { BoardSettingsModal } from './BoardSettingsModal';
import { MatchCelebrationModal } from './MatchCelebrationModal';

interface BoardWorkspaceProps {
  boardId: string;
  onBack: () => void;
}

type WorkspaceTab = 'swipe' | 'matches' | 'spots';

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

  const handleHubMatch = useCallback((match: MatchCreatedPush) => {
    setCelebratingMatch((prev) => (prev?.spotId === match.spotId ? prev : match));
  }, []);

  const { status: hubStatus } = useMatchHub({
    boardId,
    enabled: Boolean(boardQuery.data),
    onMatch: handleHubMatch,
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
      <main className="min-h-[var(--sm-viewport-height)] flex items-center justify-center p-6">
        <p className="text-sm text-[var(--sm-hint)]">Открываем доску...</p>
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

        <div className="min-w-0 flex-1 text-center">
          <h1 className="truncate text-base font-extrabold">{board.name}</h1>
          <p className="text-[11px] text-[var(--sm-hint)]">
            {board.category} ·{' '}
            <span className={hubStatus === 'connected' ? 'text-emerald-400' : 'text-amber-300'}>
              {hubStatus === 'connected' ? 'Live' : hubStatus}
            </span>
          </p>
        </div>

        <button
          type="button"
          onClick={() => setSettingsOpen(true)}
          aria-label="Настройки доски"
          className="rounded-xl border border-white/10 bg-[var(--sm-surface)] px-3 py-2 text-xs font-semibold"
        >
          ⚙
        </button>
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

        {activeTab === 'matches' && <MatchesAndConsensusView boardId={boardId} />}

        {activeTab === 'spots' && (
          <SpotsAndModerationView
            boardId={boardId}
            isAdmin={isAdmin}
            isActive={isActive}
            onError={showError}
            onNotice={showNotice}
          />
        )}
      </main>

      <nav
        aria-label="Разделы доски"
        className="sm-safe-bottom sticky bottom-0 grid grid-cols-3 gap-2 border-t border-white/10 bg-[var(--sm-bg)]/95 pt-2 backdrop-blur"
      >
        <button
          type="button"
          onClick={() => setActiveTab('swipe')}
          className={`rounded-xl py-2.5 text-xs font-bold ${
            activeTab === 'swipe'
              ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
              : 'bg-[var(--sm-surface)] text-[var(--sm-hint)]'
          }`}
        >
          Свайпы
        </button>
        <button
          type="button"
          onClick={() => setActiveTab('matches')}
          className={`rounded-xl py-2.5 text-xs font-bold ${
            activeTab === 'matches'
              ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
              : 'bg-[var(--sm-surface)] text-[var(--sm-hint)]'
          }`}
        >
          Мэтчи
        </button>
        <button
          type="button"
          onClick={() => setActiveTab('spots')}
          className={`rounded-xl py-2.5 text-xs font-bold ${
            activeTab === 'spots'
              ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
              : 'bg-[var(--sm-surface)] text-[var(--sm-hint)]'
          }`}
        >
          Места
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
