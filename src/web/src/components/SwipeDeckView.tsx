import { useCallback, useEffect, useMemo, useRef } from 'react';
import { useInfiniteQuery, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type PagedSpotsDto,
  type SpotDto,
  type VoteResultDto,
  type VoteValue,
} from '../api/client';
import { useSwipeQueue } from '../hooks/useSwipeQueue';
import { triggerHaptic } from '../lib/telegram';
import { SwipeCard, type SwipeCardHandle } from './SwipeCard';

interface SwipeDeckViewProps {
  boardId: string;
  boardCategory: string;
  isActive: boolean;
  onError: (message: string) => void;
  onVoteMatch: (spot: SpotDto, result: VoteResultDto) => void;
  onGoToSpots: () => void;
}

export function SwipeDeckView({
  boardId,
  boardCategory,
  isActive,
  onError,
  onVoteMatch,
  onGoToSpots,
}: SwipeDeckViewProps) {
  const queryClient = useQueryClient();
  const topCardRef = useRef<SwipeCardHandle | null>(null);

  const deckQuery = useInfiniteQuery({
    queryKey: ['deck', boardId],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam }) => {
      const response = await apiClient.GET('/api/boards/{boardId}/spots/deck', {
        params: {
          path: { boardId },
          query: { cursor: pageParam, limit: 20 },
        },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось загрузить колоду.'));
      }
      return response.data;
    },
    getNextPageParam: (lastPage: PagedSpotsDto) => lastPage.nextCursor ?? undefined,
  });

  const allSpots = useMemo(
    () => deckQuery.data?.pages.flatMap((p) => p.items) ?? [],
    [deckQuery.data],
  );

  const castVote = useCallback(
    async (targetBoardId: string, spotId: string, vote: VoteValue): Promise<VoteResultDto> => {
      const response = await apiClient.POST('/api/boards/{boardId}/votes', {
        params: { path: { boardId: targetBoardId } },
        body: { spotId, vote },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось отправить голос.'));
      }
      return response.data;
    },
    [],
  );

  const deleteVote = useCallback(async (targetBoardId: string, spotId: string): Promise<void> => {
    const response = await apiClient.DELETE('/api/boards/{boardId}/votes/{spotId}', {
      params: { path: { boardId: targetBoardId, spotId } },
    });
    if (response.error) {
      throw new Error(extractApiError(response.error, 'Не удалось отменить голос.'));
    }
  }, []);

  const handleQueueSuccess = useCallback(
    (result: VoteResultDto) => {
      void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['my-votes', boardId] });
      if (result.isMatch) {
        triggerHaptic('success');
        void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
        const matchedSpot = allSpots.find((s) => s.id === result.spotId);
        if (matchedSpot) {
          onVoteMatch(matchedSpot, result);
        }
      }
    },
    [allSpots, boardId, onVoteMatch, queryClient],
  );

  const handleUndoSuccess = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
    void queryClient.invalidateQueries({ queryKey: ['my-votes', boardId] });
    void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
  }, [boardId, queryClient]);

  const handleQueueError = useCallback(
    (message: string) => {
      triggerHaptic('error');
      onError(message);
    },
    [onError],
  );

  const {
    hiddenSpotIds,
    restoredSpots,
    pendingCount,
    canUndo,
    enqueueVote,
    enqueueUndo,
  } = useSwipeQueue({
    boardId,
    castVote,
    deleteVote,
    onSuccess: handleQueueSuccess,
    onUndoSuccess: handleUndoSuccess,
    onError: handleQueueError,
  });

  const visibleSpots = useMemo(() => {
    const merged: SpotDto[] = [];
    const seen = new Set<string>();

    for (const spot of restoredSpots) {
      if (!hiddenSpotIds.has(spot.id) && !seen.has(spot.id)) {
        seen.add(spot.id);
        merged.push(spot);
      }
    }

    for (const spot of allSpots) {
      if (!hiddenSpotIds.has(spot.id) && !seen.has(spot.id)) {
        seen.add(spot.id);
        merged.push(spot);
      }
    }

    return merged;
  }, [allSpots, hiddenSpotIds, restoredSpots]);

  const currentSpot = visibleSpots[0] ?? null;
  const nextSpot = visibleSpots[1] ?? null;

  useEffect(() => {
    if (visibleSpots.length <= 3 && deckQuery.hasNextPage && !deckQuery.isFetchingNextPage) {
      void deckQuery.fetchNextPage();
    }
  }, [deckQuery, visibleSpots.length]);

  useEffect(() => {
    const prefetchLimit = Math.min(3, visibleSpots.length);
    for (let i = 0; i < prefetchLimit; i++) {
      const url = visibleSpots[i]?.photoUrls[0];
      if (url) {
        const img = new Image();
        img.src = url;
      }
    }
  }, [visibleSpots]);

  const handleCardVote = useCallback(
    (spot: SpotDto, vote: VoteValue) => {
      enqueueVote(spot, vote);
    },
    [enqueueVote],
  );

  const triggerAction = useCallback(
    (vote: VoteValue) => {
      if (!currentSpot || !isActive) {
        return;
      }

      if (topCardRef.current) {
        topCardRef.current.swipe(vote);
      } else {
        enqueueVote(currentSpot, vote);
      }
    },
    [currentSpot, enqueueVote, isActive],
  );

  const handleUndo = useCallback(() => {
    if (!canUndo || !isActive) {
      return;
    }

    triggerHaptic('light');
    enqueueUndo();
  }, [canUndo, enqueueUndo, isActive]);

  useEffect(() => {
    function onKeyDown(e: KeyboardEvent) {
      if (!currentSpot || !isActive) {
        return;
      }
      if (e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement) {
        return;
      }
      if (e.key === 'ArrowRight') {
        e.preventDefault();
        triggerAction('Yes');
      } else if (e.key === 'ArrowLeft') {
        e.preventDefault();
        triggerAction('No');
      } else if (e.key === 'ArrowUp') {
        e.preventDefault();
        triggerAction('Maybe');
      } else if ((e.key === 'z' || e.key === 'Z') && (e.ctrlKey || e.metaKey)) {
        e.preventDefault();
        handleUndo();
      }
    }

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [currentSpot, handleUndo, isActive, triggerAction]);

  const undoButton = (
    <button
      type="button"
      disabled={!canUndo || !isActive}
      onClick={handleUndo}
      aria-label="Отменить последний свайп"
      title="Отменить последний свайп"
      className="flex h-11 w-11 shrink-0 items-center justify-center rounded-full border border-white/15 bg-[var(--sm-surface)] text-[var(--sm-text)] shadow-md transition hover:bg-white/10 active:scale-95 disabled:opacity-35"
    >
      <svg
        width="18"
        height="18"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2.2"
        strokeLinecap="round"
        strokeLinejoin="round"
        aria-hidden="true"
      >
        <path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8" />
        <path d="M3 3v5h5" />
      </svg>
    </button>
  );

  if (deckQuery.isLoading) {
    return (
      <div className="flex flex-1 flex-col gap-4">
        <div className="h-4 w-32 animate-pulse rounded bg-white/10" />
        <div className="overflow-hidden rounded-3xl border border-white/10 bg-[var(--sm-surface)]">
          <div className="aspect-[4/3] w-full animate-pulse bg-white/10" />
          <div className="space-y-3 p-5">
            <div className="h-6 w-2/3 animate-pulse rounded bg-white/10" />
            <div className="h-4 w-full animate-pulse rounded bg-white/10" />
            <div className="h-4 w-4/5 animate-pulse rounded bg-white/10" />
          </div>
        </div>
      </div>
    );
  }

  if (deckQuery.error) {
    return (
      <div className="space-y-3 rounded-2xl border border-rose-500/30 bg-rose-500/10 p-4 text-sm text-rose-300">
        <p>{deckQuery.error.message}</p>
        <button
          type="button"
          onClick={() => void deckQuery.refetch()}
          className="rounded-xl bg-white/10 px-3 py-1.5 text-xs font-semibold text-white"
        >
          Повторить
        </button>
      </div>
    );
  }

  if (!currentSpot) {
    return (
      <div className="flex flex-1 flex-col items-center justify-center rounded-3xl border border-dashed border-white/15 p-8 text-center">
        <div className="text-3xl" aria-hidden="true">✨</div>
        <h2 className="mt-3 text-lg font-bold">Карточки закончились</h2>
        <p className="mt-1 max-w-xs text-xs text-[var(--sm-hint)]">
          Вы оценили все доступные места на этой доске. Добавьте новые идеи или посмотрите рейтинг консенсуса.
        </p>
        <div className="mt-5 flex flex-wrap items-center justify-center gap-2.5">
          <button
            type="button"
            onClick={() => void deckQuery.refetch()}
            className="rounded-xl border border-white/15 bg-[var(--sm-surface)] px-4 py-2.5 text-xs font-semibold text-[var(--sm-text)] hover:bg-white/10"
          >
            🔄 Обновить
          </button>
          <button
            type="button"
            onClick={onGoToSpots}
            className="rounded-xl bg-[var(--sm-accent)] px-4 py-2.5 text-xs font-semibold text-[var(--sm-accent-text)]"
          >
            Добавить место
          </button>
          {undoButton}
        </div>
      </div>
    );
  }

  return (
    <div className="flex flex-1 flex-col justify-between gap-4">
      <div className="flex items-center justify-between text-xs text-[var(--sm-hint)]">
        <span>Осталось в колоде: {visibleSpots.length}</span>
        {pendingCount > 0 && <span>Синхронизация: {pendingCount}</span>}
      </div>

      <div className="relative flex flex-1 items-start justify-center">
        {nextSpot && (
          <div
            key={nextSpot.id}
            aria-hidden="true"
            className="pointer-events-none absolute inset-x-0 top-0 origin-top scale-[0.96] translate-y-3 opacity-60"
          >
            <SwipeCard
              spot={nextSpot}
              boardCategory={boardCategory}
              isTop={false}
              isActive={false}
              onVote={() => undefined}
            />
          </div>
        )}

        <div className="relative z-10 w-full">
          <SwipeCard
            ref={topCardRef}
            key={currentSpot.id}
            spot={currentSpot}
            boardCategory={boardCategory}
            isTop
            isActive={isActive}
            onVote={handleCardVote}
          />
        </div>
      </div>

      {!isActive && (
        <p className="text-center text-xs text-amber-300">
          Доска в архиве или просрочена — голосование отключено.
        </p>
      )}

      <div className="flex items-center gap-2.5 pb-2">
        {undoButton}
        <div className="grid flex-1 grid-cols-3 gap-2.5">
          <button
            type="button"
            disabled={!isActive}
            onClick={() => triggerAction('No')}
            aria-label="Нет"
            className="rounded-2xl border border-rose-500/30 bg-rose-500/15 py-3.5 text-sm font-bold text-rose-300 transition active:scale-95 disabled:opacity-40"
          >
            ✕ Нет
          </button>
          <button
            type="button"
            disabled={!isActive}
            onClick={() => triggerAction('Maybe')}
            aria-label="Возможно"
            className="rounded-2xl border border-amber-500/30 bg-amber-500/15 py-3.5 text-sm font-bold text-amber-300 transition active:scale-95 disabled:opacity-40"
          >
            ? Может
          </button>
          <button
            type="button"
            disabled={!isActive}
            onClick={() => triggerAction('Yes')}
            aria-label="Да"
            className="rounded-2xl border border-emerald-500/30 bg-emerald-500/20 py-3.5 text-sm font-bold text-emerald-300 transition active:scale-95 disabled:opacity-40"
          >
            ♥ Да
          </button>
        </div>
      </div>
    </div>
  );
}
