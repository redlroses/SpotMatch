import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useMatchHub } from '../hooks/useMatchHub';
import type { MatchCreatedPush, MatchRevokedPush, SpotUpdatedPush } from '../api/client';

const hubMocks = vi.hoisted(() => ({
  reconnectedHandler: undefined as (() => void) | undefined,
  eventHandlers: new Map<string, (payload: unknown) => void>(),
  invoke: vi.fn(async () => undefined),
  start: vi.fn(async () => undefined),
  stop: vi.fn(async () => undefined),
  withAutomaticReconnect: vi.fn(),
}));

vi.mock('@microsoft/signalr', () => {
  const connection = {
    state: 'Connected',
    start: hubMocks.start,
    stop: hubMocks.stop,
    invoke: hubMocks.invoke,
    on: (eventName: string, handler: (payload: unknown) => void) => {
      hubMocks.eventHandlers.set(eventName, handler);
    },
    onreconnecting: vi.fn(),
    onreconnected: (cb: () => void) => {
      hubMocks.reconnectedHandler = cb;
    },
    onclose: vi.fn(),
  };

  class MockHubConnectionBuilder {
    withUrl() {
      return this;
    }
    withAutomaticReconnect() {
      hubMocks.withAutomaticReconnect();
      return this;
    }
    configureLogging() {
      return this;
    }
    build() {
      return connection;
    }
  }

  return {
    HubConnectionBuilder: MockHubConnectionBuilder,
    HubConnectionState: { Connected: 'Connected' },
    LogLevel: { Warning: 3 },
  };
});

describe('useMatchHub', () => {
  beforeEach(() => {
    hubMocks.reconnectedHandler = undefined;
    hubMocks.eventHandlers = new Map();
    hubMocks.invoke.mockClear();
    hubMocks.start.mockClear();
    hubMocks.stop.mockClear();
    hubMocks.withAutomaticReconnect.mockClear();
  });

  it('joins board, invalidates queries on reconnect, and forwards MatchCreated and MatchRevoked events', async () => {
    const queryClient = new QueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');
    const onMatch = vi.fn();
    const onMatchRevoked = vi.fn();
    const onSpotUpdated = vi.fn();

    const wrapper = ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );

    const { result } = renderHook(
      () =>
        useMatchHub({
          boardId: 'board-42',
          enabled: true,
          onMatch,
          onMatchRevoked,
          onSpotUpdated,
        }),
      { wrapper },
    );

    await waitFor(() => expect(result.current.status).toBe('connected'));
    expect(hubMocks.withAutomaticReconnect).toHaveBeenCalledTimes(1);
    expect(hubMocks.invoke).toHaveBeenCalledWith('JoinBoard', 'board-42');

    act(() => {
      hubMocks.reconnectedHandler?.();
    });

    expect(hubMocks.invoke).toHaveBeenCalledWith('JoinBoard', 'board-42');
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['matches', 'board-42'] });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['deck', 'board-42'] });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['consensus', 'board-42'] });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['my-votes', 'board-42'] });

    const pushPayload: MatchCreatedPush = {
      boardId: 'board-42',
      spotId: 'spot-99',
      spotTitle: 'Kyoto Ramen',
      matchedVotesCount: 2,
      matchedAt: '2026-12-16T00:00:00Z',
      latitude: 35.0,
      longitude: 135.7,
      searchName: 'Kyoto Ramen',
      photoUrls: [],
      thumbUrls: [],
    };

    act(() => {
      hubMocks.eventHandlers.get('MatchCreated')?.(pushPayload);
    });

    expect(onMatch).toHaveBeenCalledWith(pushPayload);

    const revokedPayload: MatchRevokedPush = {
      boardId: 'board-42',
      spotId: 'spot-99',
    };

    act(() => {
      hubMocks.eventHandlers.get('MatchRevoked')?.(revokedPayload);
    });

    expect(onMatchRevoked).toHaveBeenCalledWith(revokedPayload);

    const spotUpdatedPayload: SpotUpdatedPush = {
      boardId: 'board-42',
      spotId: 'spot-99',
      status: 'Approved',
      reason: 'enriched',
    };

    invalidateSpy.mockClear();
    act(() => {
      hubMocks.eventHandlers.get('SpotUpdated')?.(spotUpdatedPayload);
    });

    expect(onSpotUpdated).toHaveBeenCalledWith(spotUpdatedPayload);
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['spots', 'board-42'] });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['spots-pending-count', 'board-42'] });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['deck', 'board-42'] });
  });
});
