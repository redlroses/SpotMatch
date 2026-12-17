import { act, renderHook, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { useSwipeQueue } from '../hooks/useSwipeQueue';
import type { VoteResultDto, VoteValue } from '../api/client';

describe('useSwipeQueue', () => {
  it('deduplicates rapid double-tap on the same spot and sends sequential requests', async () => {
    const calls: Array<{ spotId: string; vote: VoteValue }> = [];
    const castVote = vi.fn(
      async (boardId: string, spotId: string, vote: VoteValue): Promise<VoteResultDto> => {
        calls.push({ spotId, vote });
        return { boardId, spotId, vote, isMatch: false, matchedAt: null };
      },
    );

    const { result } = renderHook(() =>
      useSwipeQueue({
        boardId: 'board-1',
        castVote,
      }),
    );

    act(() => {
      expect(result.current.enqueueVote('spot-1', 'Yes')).toBe(true);
      expect(result.current.enqueueVote('spot-1', 'No')).toBe(false);
      expect(result.current.enqueueVote('spot-2', 'Maybe')).toBe(true);
    });

    expect(result.current.hiddenSpotIds.has('spot-1')).toBe(true);
    expect(result.current.hiddenSpotIds.has('spot-2')).toBe(true);

    await waitFor(() => expect(castVote).toHaveBeenCalledTimes(2));
    expect(calls).toEqual([
      { spotId: 'spot-1', vote: 'Yes' },
      { spotId: 'spot-2', vote: 'Maybe' },
    ]);
  });

  it('rolls back optimistic removal and invokes onError when vote request fails', async () => {
    const onError = vi.fn();
    let rejectVote!: (reason?: unknown) => void;

    const castVote = vi.fn(
      () =>
        new Promise<VoteResultDto>((_resolve, reject) => {
          rejectVote = reject;
        }),
    );

    const { result } = renderHook(() =>
      useSwipeQueue({
        boardId: 'board-1',
        castVote,
        onError,
      }),
    );

    act(() => {
      result.current.enqueueVote('spot-err', 'Yes');
    });

    expect(result.current.hiddenSpotIds.has('spot-err')).toBe(true);

    await act(async () => {
      rejectVote(new Error('Network timeout'));
    });

    await waitFor(() => expect(onError).toHaveBeenCalledWith('Network timeout', 'spot-err'));
    expect(result.current.hiddenSpotIds.has('spot-err')).toBe(false);
  });
});
