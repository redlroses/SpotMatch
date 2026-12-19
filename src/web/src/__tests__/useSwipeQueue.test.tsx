import { act, renderHook, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { useSwipeQueue } from '../hooks/useSwipeQueue';
import type { SpotDto, VoteResultDto, VoteValue } from '../api/client';

function makeSpot(id: string): SpotDto {
  return {
    id,
    boardId: 'board-1',
    title: `Spot ${id}`,
    locationLabel: 'Kyoto',
    category: 'Food',
    priceTier: 2,
    briefDescription: 'Great spot',
    detailedDescription: null,
    tags: ['ramen'],
    sourceUrl: null,
    latitude: null,
    longitude: null,
    searchName: null,
    photoUrls: [],
    thumbUrls: [],
    metadata: '{}',
    status: 'Approved',
    enrichmentError: null,
    createdBy: 1,
    createdAt: '2026-12-19T00:00:00Z',
    updatedAt: '2026-12-19T00:00:00Z',
    version: 1,
  };
}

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

  it('cancels an unsent queued vote on undo without calling deleteVote', async () => {
    let resolveFirst!: (value: VoteResultDto) => void;
    const castVote = vi.fn(
      (boardId: string, spotId: string, vote: VoteValue) => {
        if (spotId === 'spot-1') {
          return new Promise<VoteResultDto>((resolve) => {
            resolveFirst = resolve;
          });
        }
        return Promise.resolve({ boardId, spotId, vote, isMatch: false, matchedAt: null });
      },
    );
    const deleteVote = vi.fn(async () => undefined);

    const { result } = renderHook(() =>
      useSwipeQueue({
        boardId: 'board-1',
        castVote,
        deleteVote,
      }),
    );

    const spot1 = makeSpot('spot-1');
    const spot2 = makeSpot('spot-2');

    act(() => {
      result.current.enqueueVote(spot1, 'Yes');
      result.current.enqueueVote(spot2, 'No');
    });

    act(() => {
      const undoneId = result.current.enqueueUndo();
      expect(undoneId).toBe('spot-2');
    });

    expect(result.current.hiddenSpotIds.has('spot-2')).toBe(false);
    expect(result.current.restoredSpots.map((s) => s.id)).toEqual(['spot-2']);

    await act(async () => {
      resolveFirst({ boardId: 'board-1', spotId: 'spot-1', vote: 'Yes', isMatch: false, matchedAt: null });
    });

    await waitFor(() => expect(result.current.pendingCount).toBe(0));
    expect(castVote).toHaveBeenCalledTimes(1);
    expect(deleteVote).not.toHaveBeenCalled();
  });

  it('serializes undo after an in-flight vote and suppresses stale match callback', async () => {
    const order: string[] = [];
    let resolveVote!: (value: VoteResultDto) => void;
    const onSuccess = vi.fn();
    const onUndoSuccess = vi.fn();

    const castVote = vi.fn(
      () =>
        new Promise<VoteResultDto>((resolve) => {
          order.push('vote:start');
          resolveVote = resolve;
        }),
    );

    const deleteVote = vi.fn(async (_boardId: string, spotId: string) => {
      order.push(`undo:${spotId}`);
    });

    const { result } = renderHook(() =>
      useSwipeQueue({
        boardId: 'board-1',
        castVote,
        deleteVote,
        onSuccess,
        onUndoSuccess,
      }),
    );

    const spot = makeSpot('spot-match');

    act(() => {
      result.current.enqueueVote(spot, 'Yes');
    });

    act(() => {
      result.current.enqueueUndo();
    });

    expect(deleteVote).not.toHaveBeenCalled();
    expect(result.current.hiddenSpotIds.has('spot-match')).toBe(false);
    expect(result.current.restoredSpots.map((s) => s.id)).toEqual(['spot-match']);

    await act(async () => {
      resolveVote({
        boardId: 'board-1',
        spotId: 'spot-match',
        vote: 'Yes',
        isMatch: true,
        matchedAt: '2026-12-19T00:00:00Z',
      });
    });

    await waitFor(() => expect(deleteVote).toHaveBeenCalledWith('board-1', 'spot-match'));
    await waitFor(() => expect(onUndoSuccess).toHaveBeenCalledWith('spot-match'));
    expect(onSuccess).not.toHaveBeenCalled();
    expect(order).toEqual(['vote:start', 'undo:spot-match']);
  });
});
