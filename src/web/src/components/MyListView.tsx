import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type MyVotedSpotDto,
  type VoteValue,
} from '../api/client';
import { SpotDetailModal, type SpotDetailItem } from './SpotDetailModal';

interface MyListViewProps {
  boardId: string;
  isActive: boolean;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}

const SECTION_META: Record<
  VoteValue,
  { title: string; emoji: string; badge: string; badgeClass: string }
> = {
  Yes: {
    title: 'Хочу посетить',
    emoji: '✅',
    badge: 'ДА',
    badgeClass: 'border-emerald-400/50 bg-emerald-500/25 text-emerald-200',
  },
  Maybe: {
    title: 'Возможно',
    emoji: '🤷',
    badge: 'МОЖЕТ',
    badgeClass: 'border-amber-400/50 bg-amber-500/25 text-amber-200',
  },
  No: {
    title: 'Не интересует',
    emoji: '❌',
    badge: 'НЕТ',
    badgeClass: 'border-rose-400/50 bg-rose-500/25 text-rose-200',
  },
};

function toDetailItem(item: MyVotedSpotDto): SpotDetailItem {
  return {
    id: item.spotId,
    title: item.title,
    locationLabel: item.locationLabel,
    category: item.category,
    priceTier: item.priceTier,
    briefDescription: item.briefDescription,
    detailedDescription: item.detailedDescription,
    tags: item.tags,
    sourceUrl: item.sourceUrl,
    latitude: item.latitude,
    longitude: item.longitude,
    searchName: item.searchName,
    photoUrls: item.photoUrls,
  };
}

export function MyListView({ boardId, isActive, onError, onNotice }: MyListViewProps) {
  const queryClient = useQueryClient();
  const [selectedSpot, setSelectedSpot] = useState<MyVotedSpotDto | null>(null);
  const [confirmReset, setConfirmReset] = useState(false);

  const myVotesQuery = useQuery({
    queryKey: ['my-votes', boardId],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}/votes/my', {
        params: { path: { boardId } },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось загрузить ваш список.'));
      }
      return response.data;
    },
  });

  const invalidateAll = () => {
    void queryClient.invalidateQueries({ queryKey: ['my-votes', boardId] });
    void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
    void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
    void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
  };

  const resetAllMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.DELETE('/api/boards/{boardId}/votes', {
        params: { path: { boardId } },
      });
      if (response.error) {
        throw new Error(extractApiError(response.error, 'Не удалось сбросить голоса.'));
      }
    },
    onSuccess: () => {
      setConfirmReset(false);
      onNotice('Все ваши голоса сброшены. Места вернулись в колоду.');
      invalidateAll();
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка сброса голосов.');
    },
  });

  async function handleChangeVote(spotId: string, choice: VoteValue | 'clear'): Promise<void> {
    if (choice === 'clear') {
      const response = await apiClient.DELETE('/api/boards/{boardId}/votes/{spotId}', {
        params: { path: { boardId, spotId } },
      });
      if (response.error) {
        const message = extractApiError(response.error, 'Не удалось вернуть место в колоду.');
        onError(message);
        throw new Error(message);
      }
      onNotice('Место возвращено в колоду свайпов.');
    } else {
      const response = await apiClient.POST('/api/boards/{boardId}/votes', {
        params: { path: { boardId } },
        body: { spotId, vote: choice },
      });
      if (response.error) {
        const message = extractApiError(response.error, 'Не удалось изменить голос.');
        onError(message);
        throw new Error(message);
      }
      onNotice('Ваш голос обновлён.');
    }

    invalidateAll();
  }

  if (myVotesQuery.isLoading) {
    return (
      <div className="space-y-4">
        <div className="h-7 w-44 animate-pulse rounded-lg bg-white/10" />
        <div className="grid grid-cols-2 gap-3">
          {[1, 2, 3, 4].map((idx) => (
            <div key={idx} className="aspect-[3/4] animate-pulse rounded-2xl bg-white/10" />
          ))}
        </div>
      </div>
    );
  }

  if (myVotesQuery.error) {
    return (
      <div className="space-y-3 rounded-2xl border border-rose-500/30 bg-rose-500/10 p-4 text-xs text-rose-300">
        <p>{myVotesQuery.error.message}</p>
        <button
          type="button"
          onClick={() => void myVotesQuery.refetch()}
          className="rounded-xl bg-white/10 px-3 py-1.5 font-semibold text-white"
        >
          Повторить
        </button>
      </div>
    );
  }

  const items = myVotesQuery.data ?? [];
  const total = items.length;

  if (total === 0) {
    return (
      <div className="flex flex-1 flex-col items-center justify-center rounded-3xl border border-dashed border-white/15 p-8 text-center">
        <div className="text-3xl" aria-hidden="true">💭</div>
        <h2 className="mt-3 text-lg font-bold">Список пока пуст</h2>
        <p className="mt-1 max-w-xs text-xs text-[var(--sm-hint)]">
          Свайпайте карточки — здесь сохранятся все ваши решения «Да», «Может» и «Нет».
        </p>
      </div>
    );
  }

  const sections: Array<{ vote: VoteValue; items: MyVotedSpotDto[] }> = [
    { vote: 'Yes', items: items.filter((item) => item.vote === 'Yes') },
    { vote: 'Maybe', items: items.filter((item) => item.vote === 'Maybe') },
    { vote: 'No', items: items.filter((item) => item.vote === 'No') },
  ];

  return (
    <div className="space-y-5">
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <h2 className="text-lg font-extrabold">❤️ Мой список</h2>
          <span className="rounded-full bg-white/10 px-2.5 py-0.5 text-xs font-bold text-[var(--sm-hint)]">
            {total}
          </span>
        </div>

        {isActive &&
          (!confirmReset ? (
            <button
              type="button"
              onClick={() => setConfirmReset(true)}
              className="rounded-xl border border-rose-500/30 bg-rose-500/10 px-3 py-1.5 text-xs font-semibold text-rose-300 transition hover:bg-rose-500/20"
            >
              🗑️ Сбросить
            </button>
          ) : (
            <div className="flex items-center gap-1.5">
              <span className="text-[11px] text-[var(--sm-hint)]">Уверен?</span>
              <button
                type="button"
                disabled={resetAllMutation.isPending}
                onClick={() => resetAllMutation.mutate()}
                className="rounded-lg bg-rose-500 px-2.5 py-1 text-[11px] font-bold text-white disabled:opacity-50"
              >
                {resetAllMutation.isPending ? '...' : 'Да'}
              </button>
              <button
                type="button"
                disabled={resetAllMutation.isPending}
                onClick={() => setConfirmReset(false)}
                className="rounded-lg bg-white/10 px-2.5 py-1 text-[11px] font-semibold"
              >
                Отмена
              </button>
            </div>
          ))}
      </div>

      {sections.map(({ vote, items }) => {
        if (items.length === 0) {
          return null;
        }
        const meta = SECTION_META[vote];
        return (
          <section key={vote} className="space-y-2.5">
            <div className="flex items-center gap-2">
              <span aria-hidden="true">{meta.emoji}</span>
              <h3 className="text-sm font-bold">{meta.title}</h3>
              <span className="rounded-full bg-white/10 px-2 py-0.5 text-[11px] text-[var(--sm-hint)]">
                {items.length}
              </span>
            </div>

            <div className="grid grid-cols-2 gap-3">
              {items.map((item) => (
                <button
                  key={item.spotId}
                  type="button"
                  onClick={() => setSelectedSpot(item)}
                  className="flex flex-col overflow-hidden rounded-2xl border border-white/10 bg-[var(--sm-surface)] text-left transition hover:border-indigo-400/50 active:scale-[0.98]"
                >
                  <div className="relative aspect-[4/3] w-full overflow-hidden bg-black/30">
                    {item.thumbUrls[0] || item.photoUrls[0] ? (
                      <img
                        src={item.thumbUrls[0] || item.photoUrls[0]}
                        alt={item.title}
                        className="h-full w-full object-cover"
                      />
                    ) : (
                      <div className="flex h-full w-full items-center justify-center text-2xl opacity-60">
                        📍
                      </div>
                    )}
                    <span
                      className={`absolute left-2 top-2 rounded-full border px-2 py-0.5 text-[10px] font-bold backdrop-blur ${meta.badgeClass}`}
                    >
                      {meta.badge}
                    </span>
                  </div>
                  <div className="p-2.5">
                    <div className="truncate text-xs font-bold">{item.title}</div>
                    {item.locationLabel && (
                      <div className="mt-0.5 truncate text-[11px] text-[var(--sm-hint)]">
                        {item.locationLabel}
                      </div>
                    )}
                  </div>
                </button>
              ))}
            </div>
          </section>
        );
      })}

      {selectedSpot && (
        <SpotDetailModal
          spot={toDetailItem(selectedSpot)}
          currentVote={selectedSpot.vote}
          isActive={isActive}
          onClose={() => setSelectedSpot(null)}
          onChangeVote={(choice) => handleChangeVote(selectedSpot.spotId, choice)}
        />
      )}
    </div>
  );
}
