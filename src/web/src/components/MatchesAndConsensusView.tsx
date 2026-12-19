import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type ConsensusSpotDto,
  type MatchDto,
  type VoterDto,
} from '../api/client';
import { formatMatchesForClipboard } from '../lib/matchExport';
import { buildGoogleMapsUrl, openExternalLink, shareMatch } from '../lib/telegram';
import { SpotDetailModal, type SpotDetailItem } from './SpotDetailModal';

interface MatchesAndConsensusViewProps {
  boardId: string;
  boardName: string;
  onNotice?: (message: string) => void;
}

function matchToDetail(match: MatchDto): SpotDetailItem {
  return {
    id: match.spotId,
    title: match.spotTitle,
    locationLabel: match.locationLabel,
    category: match.category,
    priceTier: match.priceTier,
    briefDescription: match.briefDescription ?? '',
    detailedDescription: match.detailedDescription,
    tags: match.tags ?? [],
    sourceUrl: match.sourceUrl,
    latitude: match.latitude,
    longitude: match.longitude,
    searchName: match.searchName,
    photoUrls: match.photoUrls,
  };
}

function consensusToDetail(item: ConsensusSpotDto): SpotDetailItem {
  return {
    id: item.spotId,
    title: item.spotTitle,
    locationLabel: item.locationLabel,
    category: item.category,
    priceTier: item.priceTier,
    briefDescription: item.briefDescription ?? '',
    detailedDescription: item.detailedDescription,
    tags: item.tags ?? [],
    sourceUrl: item.sourceUrl,
    latitude: item.latitude,
    longitude: item.longitude,
    searchName: item.searchName,
    photoUrls: item.photoUrls,
  };
}

function VoterAvatars({ voters }: { voters?: VoterDto[] | null }) {
  if (!voters || voters.length === 0) {
    return null;
  }

  const visible = voters.slice(0, 5);
  const overflow = voters.length - visible.length;

  return (
    <div className="mt-2 flex items-center">
      <div className="flex -space-x-2">
        {visible.map((voter) => {
          const tooltip = voter.username
            ? `${voter.firstName} (@${voter.username})`
            : voter.firstName;
          return voter.photoUrl ? (
            <img
              key={voter.telegramId}
              src={voter.photoUrl}
              alt={voter.firstName}
              title={tooltip}
              className="h-6 w-6 rounded-full border-2 border-[var(--sm-surface)] object-cover"
            />
          ) : (
            <span
              key={voter.telegramId}
              title={tooltip}
              className="flex h-6 w-6 items-center justify-center rounded-full border-2 border-[var(--sm-surface)] bg-indigo-500/40 text-[10px] font-bold text-indigo-100"
            >
              {voter.firstName.slice(0, 1).toUpperCase() || '?'}
            </span>
          );
        })}
      </div>
      {overflow > 0 && (
        <span className="ml-1.5 rounded-full bg-white/10 px-1.5 py-0.5 text-[10px] font-semibold text-[var(--sm-hint)]">
          +{overflow}
        </span>
      )}
    </div>
  );
}

export function MatchesAndConsensusView({
  boardId,
  boardName,
  onNotice,
}: MatchesAndConsensusViewProps) {
  const [subTab, setSubTab] = useState<'matches' | 'consensus'>('matches');
  const [inspecting, setInspecting] = useState<SpotDetailItem | null>(null);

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

  async function handleExportMatches() {
    const items = matchesQuery.data ?? [];
    if (items.length === 0) {
      return;
    }

    const formatted = formatMatchesForClipboard(boardName, items);
    if (typeof navigator !== 'undefined' && navigator.clipboard) {
      await navigator.clipboard.writeText(formatted);
      onNotice?.('Список мэтчей скопирован в буфер обмена.');
    }
  }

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
          {(matchesQuery.data?.length ?? 0) > 0 && (
            <button
              type="button"
              onClick={() => void handleExportMatches()}
              className="w-full rounded-xl border border-white/10 bg-[var(--sm-surface)] py-2 text-xs font-semibold text-indigo-200 hover:border-indigo-400/50"
            >
              📋 Скопировать список мэтчей
            </button>
          )}
          {matchesQuery.isLoading && (
            <div className="space-y-3">
              {[1, 2, 3].map((idx) => (
                <div key={idx} className="h-24 animate-pulse rounded-2xl bg-white/10" />
              ))}
            </div>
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
                role="button"
                tabIndex={0}
                onClick={() => setInspecting(matchToDetail(match))}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' || e.key === ' ') {
                    e.preventDefault();
                    setInspecting(matchToDetail(match));
                  }
                }}
                className="flex cursor-pointer gap-3 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-3 transition hover:border-indigo-400/50"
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
                  <VoterAvatars voters={match.voters} />
                  <div className="mt-2.5 flex flex-wrap gap-2">
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation();
                        openExternalLink(mapUrl);
                      }}
                      className="rounded-lg bg-white/10 px-2.5 py-1.5 text-[11px] font-semibold hover:bg-white/20"
                    >
                      На карте
                    </button>
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation();
                        shareMatch(match.spotTitle, mapUrl);
                      }}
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
            <div className="space-y-3">
              {[1, 2, 3].map((idx) => (
                <div key={idx} className="h-16 animate-pulse rounded-2xl bg-white/10" />
              ))}
            </div>
          )}
          {consensusQuery.data?.length === 0 && (
            <div className="rounded-2xl border border-dashed border-white/15 p-8 text-center text-xs text-[var(--sm-hint)]">
              Оцените хотя бы одно место, чтобы увидеть Double-Blind рейтинг.
            </div>
          )}
          {consensusQuery.data?.map((item: ConsensusSpotDto, index: number) => (
            <article
              key={item.spotId}
              role="button"
              tabIndex={0}
              onClick={() => setInspecting(consensusToDetail(item))}
              onKeyDown={(e) => {
                if (e.key === 'Enter' || e.key === ' ') {
                  e.preventDefault();
                  setInspecting(consensusToDetail(item));
                }
              }}
              className="flex cursor-pointer items-center justify-between gap-3 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-3.5 transition hover:border-indigo-400/50"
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

      {inspecting && (
        <SpotDetailModal spot={inspecting} onClose={() => setInspecting(null)} />
      )}
    </div>
  );
}
