import { useCallback, useEffect, useMemo, useRef, useState, type PointerEvent } from 'react';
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
  const [photoIndex, setPhotoIndex] = useState(0);
  const [expanded, setExpanded] = useState(false);
  const [dragOffsetX, setDragOffsetX] = useState(0);
  const dragStartXRef = useRef<number | null>(null);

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

  const handleQueueSuccess = useCallback(
    (result: VoteResultDto) => {
      void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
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

  const handleQueueError = useCallback(
    (message: string) => {
      triggerHaptic('error');
      onError(message);
    },
    [onError],
  );

  const { hiddenSpotIds, pendingCount, enqueueVote } = useSwipeQueue({
    boardId,
    castVote,
    onSuccess: handleQueueSuccess,
    onError: handleQueueError,
  });

  const visibleSpots = useMemo(
    () => allSpots.filter((s) => !hiddenSpotIds.has(s.id)),
    [allSpots, hiddenSpotIds],
  );

  const currentSpot = visibleSpots[0] ?? null;

  useEffect(() => {
    setPhotoIndex(0);
    setExpanded(false);
    setDragOffsetX(0);
  }, [currentSpot?.id]);

  useEffect(() => {
    if (visibleSpots.length <= 3 && deckQuery.hasNextPage && !deckQuery.isFetchingNextPage) {
      void deckQuery.fetchNextPage();
    }
  }, [deckQuery, visibleSpots.length]);

  const handleSwipe = useCallback(
    (vote: VoteValue) => {
      if (!currentSpot || !isActive) {
        return;
      }

      triggerHaptic(vote === 'Yes' ? 'medium' : 'light');
      enqueueVote(currentSpot.id, vote);
      setDragOffsetX(0);
    },
    [currentSpot, enqueueVote, isActive],
  );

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
        handleSwipe('Yes');
      } else if (e.key === 'ArrowLeft') {
        e.preventDefault();
        handleSwipe('No');
      } else if (e.key === 'ArrowUp') {
        e.preventDefault();
        handleSwipe('Maybe');
      }
    }

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [currentSpot, handleSwipe, isActive]);

  function handlePointerDown(e: PointerEvent<HTMLDivElement>) {
    if (!isActive) {
      return;
    }
    dragStartXRef.current = e.clientX;
  }

  function handlePointerMove(e: PointerEvent<HTMLDivElement>) {
    if (dragStartXRef.current === null) {
      return;
    }
    setDragOffsetX(e.clientX - dragStartXRef.current);
  }

  function handlePointerUp() {
    if (dragStartXRef.current === null) {
      return;
    }
    if (dragOffsetX > 90) {
      handleSwipe('Yes');
    } else if (dragOffsetX < -90) {
      handleSwipe('No');
    } else {
      setDragOffsetX(0);
    }
    dragStartXRef.current = null;
  }

  if (deckQuery.isLoading) {
    return (
      <div className="flex flex-1 flex-col items-center justify-center p-8 text-center">
        <div className="h-9 w-9 animate-spin rounded-full border-4 border-indigo-500 border-t-transparent" />
        <p className="mt-3 text-sm text-[var(--sm-hint)]">Готовим карточки...</p>
      </div>
    );
  }

  if (deckQuery.error) {
    return (
      <div className="rounded-2xl border border-rose-500/30 bg-rose-500/10 p-4 text-sm text-rose-300">
        {deckQuery.error.message}
      </div>
    );
  }

  if (!currentSpot) {
    return (
      <div className="flex flex-1 flex-col items-center justify-center rounded-3xl border border-dashed border-white/15 p-8 text-center">
        <div className="text-3xl">✨</div>
        <h2 className="mt-3 text-lg font-bold">Карточки закончились</h2>
        <p className="mt-1 max-w-xs text-xs text-[var(--sm-hint)]">
          Вы оценили все доступные места на этой доске. Добавьте новые идеи или посмотрите рейтинг консенсуса.
        </p>
        <button
          type="button"
          onClick={onGoToSpots}
          className="mt-5 rounded-xl bg-[var(--sm-accent)] px-4 py-2.5 text-xs font-semibold text-[var(--sm-accent-text)]"
        >
          Добавить место
        </button>
      </div>
    );
  }

  const photos = currentSpot.photoUrls;
  const activePhoto = photos[photoIndex] ?? null;

  return (
    <div className="flex flex-1 flex-col justify-between gap-4">
      <div className="flex items-center justify-between text-xs text-[var(--sm-hint)]">
        <span>Осталось в колоде: {visibleSpots.length}</span>
        {pendingCount > 0 && <span>Синхронизация: {pendingCount}</span>}
      </div>

      <article
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={handlePointerUp}
        onPointerCancel={handlePointerUp}
        style={{
          transform: `translateX(${dragOffsetX}px) rotate(${dragOffsetX * 0.03}deg)`,
        }}
        className="relative flex flex-col overflow-hidden rounded-3xl border border-white/10 bg-[var(--sm-surface)] shadow-xl transition-transform duration-150 select-none touch-pan-y"
      >
        <div className="relative aspect-[4/3] w-full overflow-hidden bg-gradient-to-br from-indigo-900/70 via-zinc-900 to-fuchsia-900/60">
          {activePhoto ? (
            <img
              src={activePhoto}
              alt={currentSpot.title}
              className="h-full w-full object-cover"
              draggable={false}
            />
          ) : (
            <div className="flex h-full w-full flex-col items-center justify-center p-6 text-center">
              <span className="rounded-full bg-white/10 px-3 py-1 text-xs font-semibold">
                {currentSpot.category || boardCategory}
              </span>
              <span className="mt-2 text-lg font-bold text-white/90">{currentSpot.title}</span>
            </div>
          )}

          {dragOffsetX > 35 && (
            <div className="absolute left-4 top-4 rounded-xl border-2 border-emerald-400 bg-emerald-500/20 px-3 py-1 text-sm font-black text-emerald-300">
              YES
            </div>
          )}
          {dragOffsetX < -35 && (
            <div className="absolute right-4 top-4 rounded-xl border-2 border-rose-400 bg-rose-500/20 px-3 py-1 text-sm font-black text-rose-300">
              NOPE
            </div>
          )}

          {photos.length > 1 && (
            <>
              <div className="absolute inset-x-3 top-2 flex gap-1">
                {photos.map((url, idx) => (
                  <span
                    key={url}
                    className={`h-1 flex-1 rounded-full ${idx === photoIndex ? 'bg-white' : 'bg-white/30'}`}
                  />
                ))}
              </div>
              <button
                type="button"
                aria-label="Предыдущее фото"
                onClick={() => setPhotoIndex((i) => (i > 0 ? i - 1 : photos.length - 1))}
                className="absolute inset-y-0 left-0 w-1/3"
              />
              <button
                type="button"
                aria-label="Следующее фото"
                onClick={() => setPhotoIndex((i) => (i + 1) % photos.length)}
                className="absolute inset-y-0 right-0 w-1/3"
              />
            </>
          )}
        </div>

        <div className="space-y-3 p-5">
          <div className="flex items-start justify-between gap-2">
            <div>
              <h2 className="text-xl font-extrabold leading-tight">{currentSpot.title}</h2>
              {currentSpot.locationLabel && (
                <p className="mt-0.5 text-xs text-[var(--sm-hint)]">📍 {currentSpot.locationLabel}</p>
              )}
            </div>
            {currentSpot.priceTier && (
              <span className="rounded-lg bg-white/10 px-2 py-1 text-xs font-semibold text-emerald-300">
                {'$'.repeat(currentSpot.priceTier)}
              </span>
            )}
          </div>

          <p className="text-sm text-[var(--sm-text)]/90">{currentSpot.briefDescription}</p>

          {currentSpot.detailedDescription && (
            <div>
              <button
                type="button"
                onClick={() => setExpanded((prev) => !prev)}
                className="text-xs font-semibold text-[var(--sm-link)]"
              >
                {expanded ? 'Скрыть подробности' : 'Подробнее от AI'}
              </button>
              {expanded && (
                <p className="mt-2 whitespace-pre-line text-xs leading-relaxed text-[var(--sm-hint)]">
                  {currentSpot.detailedDescription}
                </p>
              )}
            </div>
          )}

          {currentSpot.tags.length > 0 && (
            <div className="flex flex-wrap gap-1.5">
              {currentSpot.tags.map((tag) => (
                <span key={tag} className="rounded-full bg-white/10 px-2.5 py-0.5 text-[11px] text-[var(--sm-hint)]">
                  #{tag}
                </span>
              ))}
            </div>
          )}
        </div>
      </article>

      {!isActive && (
        <p className="text-center text-xs text-amber-300">
          Доска в архиве или просрочена — голосование отключено.
        </p>
      )}

      <div className="grid grid-cols-3 gap-3 pb-2">
        <button
          type="button"
          disabled={!isActive}
          onClick={() => handleSwipe('No')}
          aria-label="Нет"
          className="rounded-2xl border border-rose-500/30 bg-rose-500/15 py-3.5 text-sm font-bold text-rose-300 transition active:scale-95 disabled:opacity-40"
        >
          ✕ Нет
        </button>
        <button
          type="button"
          disabled={!isActive}
          onClick={() => handleSwipe('Maybe')}
          aria-label="Возможно"
          className="rounded-2xl border border-amber-500/30 bg-amber-500/15 py-3.5 text-sm font-bold text-amber-300 transition active:scale-95 disabled:opacity-40"
        >
          ? Может
        </button>
        <button
          type="button"
          disabled={!isActive}
          onClick={() => handleSwipe('Yes')}
          aria-label="Да"
          className="rounded-2xl border border-emerald-500/30 bg-emerald-500/20 py-3.5 text-sm font-bold text-emerald-300 transition active:scale-95 disabled:opacity-40"
        >
          ♥ Да
        </button>
      </div>
    </div>
  );
}
