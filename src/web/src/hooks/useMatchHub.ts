import { useEffect, useRef, useState } from 'react';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { useQueryClient } from '@tanstack/react-query';
import {
  getAccessToken,
  type MatchCreatedPush,
  type MatchRevokedPush,
  type SpotUpdatedPush,
} from '../api/client';
import { triggerHaptic } from '../lib/telegram';

export type HubStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

interface UseMatchHubOptions {
  boardId: string;
  enabled?: boolean;
  onMatch?: (match: MatchCreatedPush) => void;
  onMatchRevoked?: (revoked: MatchRevokedPush) => void;
  onSpotUpdated?: (update: SpotUpdatedPush) => void;
}

export function useMatchHub({
  boardId,
  enabled = true,
  onMatch,
  onMatchRevoked,
  onSpotUpdated,
}: UseMatchHubOptions): { status: HubStatus } {
  const queryClient = useQueryClient();
  const [status, setStatus] = useState<HubStatus>('disconnected');
  const onMatchRef = useRef(onMatch);
  const onMatchRevokedRef = useRef(onMatchRevoked);
  const onSpotUpdatedRef = useRef(onSpotUpdated);
  onMatchRef.current = onMatch;
  onMatchRevokedRef.current = onMatchRevoked;
  onSpotUpdatedRef.current = onSpotUpdated;

  useEffect(() => {
    if (!enabled || !boardId) {
      setStatus('disconnected');
      return;
    }

    let disposed = false;

    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/matches', {
        accessTokenFactory: () => getAccessToken() ?? '',
      })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    connection.onreconnecting(() => {
      if (!disposed) {
        setStatus('reconnecting');
      }
    });

    connection.onreconnected(() => {
      if (disposed) {
        return;
      }

      setStatus('connected');
      void connection.invoke('JoinBoard', boardId);
      void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['my-votes', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots-pending-count', boardId] });
    });

    connection.onclose(() => {
      if (!disposed) {
        setStatus('disconnected');
      }
    });

    connection.on('MatchCreated', (payload: MatchCreatedPush) => {
      if (disposed || payload.boardId !== boardId) {
        return;
      }

      triggerHaptic('success');
      void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
      onMatchRef.current?.(payload);
    });

    connection.on('MatchRevoked', (payload: MatchRevokedPush) => {
      if (disposed || payload.boardId !== boardId) {
        return;
      }

      void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
      onMatchRevokedRef.current?.(payload);
    });

    connection.on('SpotUpdated', (payload: SpotUpdatedPush) => {
      if (disposed || payload.boardId !== boardId) {
        return;
      }

      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots-pending-count', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });

      if (payload.reason === 'deleted' || payload.reason === 'updated' || payload.reason === 'enriched') {
        void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
        void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
      }

      onSpotUpdatedRef.current?.(payload);
    });

    setStatus('connecting');
    void (async () => {
      try {
        await connection.start();
        if (disposed) {
          await connection.stop();
          return;
        }
        await connection.invoke('JoinBoard', boardId);
        if (!disposed) {
          setStatus('connected');
        }
      } catch {
        if (!disposed) {
          setStatus('disconnected');
        }
      }
    })();

    return () => {
      disposed = true;
      if (connection.state === HubConnectionState.Connected) {
        void connection.invoke('LeaveBoard', boardId).catch(() => undefined);
      }
      void connection.stop();
    };
  }, [boardId, enabled, queryClient]);

  return { status };
}
