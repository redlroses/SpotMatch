import { useCallback, useEffect, useRef, useState } from 'react';
import type { SpotDto, VoteResultDto, VoteValue } from '../api/client';

interface VoteQueueJob {
  type: 'vote';
  spotId: string;
  vote: VoteValue;
  spot?: SpotDto;
}

interface UndoQueueJob {
  type: 'undo';
  spotId: string;
  previousVote: VoteValue;
  spot?: SpotDto;
}

type QueueJob = VoteQueueJob | UndoQueueJob;

interface HistoryEntry {
  spotId: string;
  vote: VoteValue;
  spot?: SpotDto;
}

interface UseSwipeQueueOptions {
  boardId: string;
  castVote: (boardId: string, spotId: string, vote: VoteValue) => Promise<VoteResultDto>;
  deleteVote?: (boardId: string, spotId: string) => Promise<void>;
  onSuccess?: (result: VoteResultDto) => void;
  onUndoSuccess?: (spotId: string) => void;
  onError?: (message: string, spotId: string) => void;
}

function findLastIndex<T>(items: T[], predicate: (item: T) => boolean): number {
  for (let i = items.length - 1; i >= 0; i--) {
    if (predicate(items[i])) {
      return i;
    }
  }
  return -1;
}

export function useSwipeQueue({
  boardId,
  castVote,
  deleteVote,
  onSuccess,
  onUndoSuccess,
  onError,
}: UseSwipeQueueOptions) {
  const [hiddenSpotIds, setHiddenSpotIds] = useState<Set<string>>(() => new Set());
  const [restoredSpots, setRestoredSpots] = useState<SpotDto[]>([]);
  const [pendingCount, setPendingCount] = useState(0);
  const [undoCount, setUndoCount] = useState(0);

  const hiddenRef = useRef<Set<string>>(new Set());
  const restoredRef = useRef<SpotDto[]>([]);
  const historyRef = useRef<HistoryEntry[]>([]);
  const queueRef = useRef<QueueJob[]>([]);
  const inFlightSpotIdRef = useRef<string | null>(null);
  const processingRef = useRef(false);

  const syncPendingCount = useCallback(() => {
    setPendingCount(queueRef.current.length + (inFlightSpotIdRef.current ? 1 : 0));
  }, []);

  useEffect(() => {
    hiddenRef.current = new Set();
    restoredRef.current = [];
    historyRef.current = [];
    queueRef.current = [];
    inFlightSpotIdRef.current = null;
    setHiddenSpotIds(new Set());
    setRestoredSpots([]);
    setPendingCount(0);
    setUndoCount(0);
  }, [boardId]);

  const drainQueue = useCallback(async () => {
    if (processingRef.current) {
      return;
    }

    processingRef.current = true;
    try {
      while (queueRef.current.length > 0) {
        const job = queueRef.current.shift()!;
        inFlightSpotIdRef.current = job.spotId;
        syncPendingCount();

        if (job.type === 'vote') {
          try {
            const result = await castVote(boardId, job.spotId, job.vote);
            const hasPendingUndo = queueRef.current.some(
              (pending) => pending.type === 'undo' && pending.spotId === job.spotId,
            );
            if (!hasPendingUndo) {
              onSuccess?.(result);
            }
          } catch (err) {
            const hasPendingUndo = queueRef.current.some(
              (pending) => pending.type === 'undo' && pending.spotId === job.spotId,
            );
            if (!hasPendingUndo) {
              const nextHidden = new Set(hiddenRef.current);
              nextHidden.delete(job.spotId);
              hiddenRef.current = nextHidden;
              setHiddenSpotIds(nextHidden);

              const idx = findLastIndex(historyRef.current, (h) => h.spotId === job.spotId);
              if (idx >= 0) {
                historyRef.current.splice(idx, 1);
                setUndoCount(historyRef.current.length);
              }

              const message = err instanceof Error ? err.message : 'Не удалось сохранить голос.';
              onError?.(message, job.spotId);
            }
          } finally {
            inFlightSpotIdRef.current = null;
            syncPendingCount();
          }
        } else {
          try {
            if (deleteVote) {
              await deleteVote(boardId, job.spotId);
            }
            onUndoSuccess?.(job.spotId);
          } catch (err) {
            const nextHidden = new Set(hiddenRef.current);
            nextHidden.add(job.spotId);
            hiddenRef.current = nextHidden;
            setHiddenSpotIds(nextHidden);

            const nextRestored = restoredRef.current.filter((s) => s.id !== job.spotId);
            restoredRef.current = nextRestored;
            setRestoredSpots(nextRestored);

            historyRef.current.push({
              spotId: job.spotId,
              vote: job.previousVote,
              spot: job.spot,
            });
            setUndoCount(historyRef.current.length);

            const message = err instanceof Error ? err.message : 'Не удалось отменить голос.';
            onError?.(message, job.spotId);
          } finally {
            inFlightSpotIdRef.current = null;
            syncPendingCount();
          }
        }
      }
    } finally {
      inFlightSpotIdRef.current = null;
      processingRef.current = false;
      syncPendingCount();
    }
  }, [boardId, castVote, deleteVote, onError, onSuccess, onUndoSuccess, syncPendingCount]);

  const enqueueVote = useCallback(
    (spotOrId: string | SpotDto, vote: VoteValue): boolean => {
      const spotId = typeof spotOrId === 'string' ? spotOrId : spotOrId.id;
      const spot = typeof spotOrId === 'string' ? undefined : spotOrId;

      const hasPendingVote =
        (inFlightSpotIdRef.current === spotId && hiddenRef.current.has(spotId)) ||
        queueRef.current.some((job) => job.type === 'vote' && job.spotId === spotId);

      if (hiddenRef.current.has(spotId) || hasPendingVote) {
        return false;
      }

      const nextHidden = new Set(hiddenRef.current);
      nextHidden.add(spotId);
      hiddenRef.current = nextHidden;
      setHiddenSpotIds(nextHidden);

      if (restoredRef.current.some((s) => s.id === spotId)) {
        const nextRestored = restoredRef.current.filter((s) => s.id !== spotId);
        restoredRef.current = nextRestored;
        setRestoredSpots(nextRestored);
      }

      historyRef.current.push({ spotId, vote, spot });
      setUndoCount(historyRef.current.length);

      queueRef.current.push({ type: 'vote', spotId, vote, spot });
      syncPendingCount();

      void drainQueue();
      return true;
    },
    [drainQueue, syncPendingCount],
  );

  const enqueueUndo = useCallback((): string | null => {
    const entry = historyRef.current.pop();
    if (!entry) {
      return null;
    }

    setUndoCount(historyRef.current.length);

    const nextHidden = new Set(hiddenRef.current);
    nextHidden.delete(entry.spotId);
    hiddenRef.current = nextHidden;
    setHiddenSpotIds(nextHidden);

    if (entry.spot) {
      const nextRestored = [
        entry.spot,
        ...restoredRef.current.filter((s) => s.id !== entry.spotId),
      ];
      restoredRef.current = nextRestored;
      setRestoredSpots(nextRestored);
    }

    const unsentVoteIndex = findLastIndex(
      queueRef.current,
      (job) => job.type === 'vote' && job.spotId === entry.spotId,
    );

    if (unsentVoteIndex >= 0) {
      queueRef.current.splice(unsentVoteIndex, 1);
      syncPendingCount();
      onUndoSuccess?.(entry.spotId);
      return entry.spotId;
    }

    if (deleteVote) {
      queueRef.current.push({
        type: 'undo',
        spotId: entry.spotId,
        previousVote: entry.vote,
        spot: entry.spot,
      });
      syncPendingCount();
      void drainQueue();
    } else {
      onUndoSuccess?.(entry.spotId);
    }

    return entry.spotId;
  }, [deleteVote, drainQueue, onUndoSuccess, syncPendingCount]);

  return {
    hiddenSpotIds,
    restoredSpots,
    pendingCount,
    canUndo: undoCount > 0,
    enqueueVote,
    enqueueUndo,
  };
}
