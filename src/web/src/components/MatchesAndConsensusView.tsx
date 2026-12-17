import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type ConsensusSpotDto,
  type MatchDto,
} from '../api/client';
import { buildGoogleMapsUrl, openExternalLink, shareMatch } from '../lib/telegram';

interface MatchesAndConsensusViewProps {
  boardId: string;
}

export function MatchesAndConsensusView({ boardId }: MatchesAndConsensusViewProps) {
  const [subTab, setSubTab] = useState<'matches' | 'consensus'>('matches');

  const matchesQuery = useQuery({
    queryKey: ['matches', boardId],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}/matches', {
        params: { path: { boardId } },
      });
      if (response.error) {
        throw new Error(extractApiError(response.error, 'Не удалось загрузить мэтчи.'));
      }
      return response.data ?? [];
    },
  });

  const consensusQuery = useQuery({
    queryKey: ['consensus', boardId],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}/consensus', {
        params: { path: { boardId } },
      });
      if (response.error) {
        throw new Error(extractApiError(response.error, 'Не удалось загрузить консенсус.'));
      }
      return response.data ?? [];
    },
  });

  return (
    <div className="space-y-4">
      <div className="grid grid-cols-2 gap-2 rounded-2xl bg-[var(--sm-surface)] p-1">
        <button
          type="button"
          onClick={() => setSubTab('matches')}
          className={`rounded-xl py-2 text-xs font-bold transition ${
            subTab === 'matches' ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]' : 'text-[var(--sm-hint)]'
          }`}
        >
          Мэтчи ({matchesQuery.data?.length ?? 0})
        </button>
        <button
          type="button"
          onClick={() => setSubTab('consensus')}
          className={`rounded-xl py-2 text-xs font-bold transition ${
            subTab === 'consensus' ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]' : 'text-[var(--sm-hint)]'
          }`}
        >
          Консенсус ({consensusQuery.data?.length ?? 0})
        </button>
      </div>

      {subTab === 'matches' && (
        <div className="space-y-3">
          {matchesQuery.isLoading && (
            <p className="py-8 text-center text-xs text-[var(--sm-hint)]">Загрузка мэтчей...</p>
          )}
          {matchesQuery.data?.length === 0 && (
            <div className="rounded-2xl border border-dashed border-white/15 p-8 text-center text-xs text-[var(--sm-hint)]">
              Пока нет совпадений. Свайпайте карточки!
            </div>
          )}
          {matchesQuery.data?.map((match: MatchDto) => {
            const mapUrl = buildGoogleMapsUrl(
              match.spotTitle,
              match.latitude,
              match.longitude,
              match.searchName,
            );

            return (
              <article
                key={match.spotId}
                className="flex gap-3 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-3"
              >
                {match.thumbUrls[0] ? (
                  <img
                    src={match.thumbUrls[0]}
                    alt={match.spotTitle}
                    className="h-20 w-20 shrink-0 rounded-xl object-cover"
                  />
                ) : (
                  <div className="flex h-20 w-20 shrink-0 items-center justify-center rounded-xl bg-indigo-500/20 text-lg font-bold">
                    🔥
                  </div>
                )}

                <div className="min-w-0 flex-1">
                  <h3 className="truncate text-sm font-bold">{match.spotTitle}</h3>
                  <p className="mt-0.5 text-xs text-[var(--sm-hint)]">
                    Да: {match.yesCount} · Может: {match.maybeCount} · Нет: {match.noCount}
                  </p>
                  <div className="mt-2.5 flex flex-wrap gap-2">
                    <button
                      type="button"
                      onClick={() => openExternalLink(mapUrl)}
                      className="rounded-lg bg-white/10 px-2.5 py-1.5 text-[11px] font-semibold hover:bg-white/20"
                    >
                      На карте
                    </button>
                    <button
                      type="button"
                      onClick={() => shareMatch(match.spotTitle, mapUrl)}
                      className="rounded-lg bg-indigo-500/20 px-2.5 py-1.5 text-[11px] font-semibold text-indigo-300 hover:bg-indigo-500/30"
                    >
                      Поделиться
                    </button>
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}

      {subTab === 'consensus' && (
        <div className="space-y-3">
          {consensusQuery.isLoading && (
            <p className="py-8 text-center text-xs text-[var(--sm-hint)]">Загрузка рейтинга...</p>
          )}
          {consensusQuery.data?.length === 0 && (
            <div className="rounded-2xl border border-dashed border-white/15 p-8 text-center text-xs text-[var(--sm-hint)]">
              Оцените хотя бы одно место, чтобы увидеть Double-Blind рейтинг.
            </div>
          )}
          {consensusQuery.data?.map((item: ConsensusSpotDto, index: number) => (
            <article
              key={item.spotId}
              className="flex items-center justify-between gap-3 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-3.5"
            >
              <div className="min-w-0 flex-1">
                <div className="flex items-center gap-2">
                  <span className="text-xs font-bold text-[var(--sm-hint)]">#{index + 1}</span>
                  <h3 className="truncate text-sm font-bold">{item.spotTitle}</h3>
                  {item.isMatch && (
                    <span className="rounded-full bg-emerald-500/20 px-2 py-0.5 text-[10px] font-bold text-emerald-300">
                      MATCH
                    </span>
                  )}
                </div>
                <p className="mt-1 text-xs text-[var(--sm-hint)]">
                  👍 {item.yesCount} · 🤔 {item.maybeCount} · 👎 {item.noCount}
                  {item.myVote ? ` · Ваш голос: ${item.myVote}` : ''}
                </p>
              </div>
              <div className="rounded-xl bg-black/30 px-3 py-1.5 text-sm font-extrabold text-indigo-300">
                {item.score > 0 ? `+${item.score}` : item.score}
              </div>
            </article>
          ))}
        </div>
      )}
    </div>
  );
}
