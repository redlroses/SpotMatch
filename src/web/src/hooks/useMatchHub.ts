import { useEffect, useRef, useState } from 'react';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { useQueryClient } from '@tanstack/react-query';
import { getAccessToken, type MatchCreatedPush } from '../api/client';
import { triggerHaptic } from '../lib/telegram';

export type HubStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

interface UseMatchHubOptions {
  boardId: string;
  enabled?: boolean;
  onMatch?: (match: MatchCreatedPush) => void;
}

export function useMatchHub({
  boardId,
  enabled = true,
  onMatch,
}: UseMatchHubOptions): { status: HubStatus } {
  const queryClient = useQueryClient();
  const [status, setStatus] = useState<HubStatus>('disconnected');
  const onMatchRef = useRef(onMatch);
  onMatchRef.current = onMatch;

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
