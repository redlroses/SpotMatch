import { useCallback, useEffect, useRef, useState } from 'react';
import type { VoteResultDto, VoteValue } from '../api/client';

interface SwipeJob {
  spotId: string;
  vote: VoteValue;
}

interface UseSwipeQueueOptions {
  boardId: string;
  castVote: (boardId: string, spotId: string, vote: VoteValue) => Promise<VoteResultDto>;
  onSuccess?: (result: VoteResultDto) => void;
  onError?: (message: string, spotId: string) => void;
}

export function useSwipeQueue({
  boardId,
  castVote,
  onSuccess,
  onError,
}: UseSwipeQueueOptions) {
  const [hiddenSpotIds, setHiddenSpotIds] = useState<Set<string>>(() => new Set());
  const [pendingCount, setPendingCount] = useState(0);

  const hiddenRef = useRef<Set<string>>(new Set());
  const inFlightRef = useRef<Set<string>>(new Set());
  const queueRef = useRef<SwipeJob[]>([]);
  const processingRef = useRef(false);

  useEffect(() => {
    hiddenRef.current = new Set();
    inFlightRef.current = new Set();
    queueRef.current = [];
    setHiddenSpotIds(new Set());
    setPendingCount(0);
  }, [boardId]);

  const drainQueue = useCallback(async () => {
    if (processingRef.current) {
      return;
    }

    processingRef.current = true;
    try {
      while (queueRef.current.length > 0) {
        const job = queueRef.current.shift()!;
        try {
          const result = await castVote(boardId, job.spotId, job.vote);
          onSuccess?.(result);
        } catch (err) {
          const nextHidden = new Set(hiddenRef.current);
          nextHidden.delete(job.spotId);
          hiddenRef.current = nextHidden;
          setHiddenSpotIds(nextHidden);

          const message = err instanceof Error ? err.message : 'Не удалось сохранить голос.';
          onError?.(message, job.spotId);
        } finally {
          inFlightRef.current.delete(job.spotId);
          setPendingCount(queueRef.current.length + inFlightRef.current.size);
        }
      }
    } finally {
      processingRef.current = false;
    }
  }, [boardId, castVote, onError, onSuccess]);

  const enqueueVote = useCallback(
    (spotId: string, vote: VoteValue): boolean => {
      if (hiddenRef.current.has(spotId) || inFlightRef.current.has(spotId)) {
        return false;
      }

      const nextHidden = new Set(hiddenRef.current);
      nextHidden.add(spotId);
      hiddenRef.current = nextHidden;
      setHiddenSpotIds(nextHidden);

      inFlightRef.current.add(spotId);
      queueRef.current.push({ spotId, vote });
      setPendingCount(queueRef.current.length + inFlightRef.current.size);

      void drainQueue();
      return true;
    },
    [drainQueue],
  );

  return {
    hiddenSpotIds,
    pendingCount,
    enqueueVote,
  };
}
