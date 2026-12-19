import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type SpotDto,
  type SpotStatus,
} from '../api/client';
import { SpotDetailModal, type SpotDetailItem } from './SpotDetailModal';
import { SpotEditModal } from './SpotEditModal';
import { SuggestSpotForm } from './SuggestSpotForm';

interface SpotsAndModerationViewProps {
  boardId: string;
  boardCategory: string;
  currentTelegramId?: number;
  isAdmin: boolean;
  isActive: boolean;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}

function parseDuplicateInfo(metadataJson: string): { id: string; title: string | null } | null {
  try {
    const parsed = JSON.parse(metadataJson) as Record<string, unknown>;
    if (typeof parsed.possibleDuplicateOfSpotId !== 'string') {
      return null;
    }

    return {
      id: parsed.possibleDuplicateOfSpotId,
      title:
        typeof parsed.possibleDuplicateOfTitle === 'string' && parsed.possibleDuplicateOfTitle.trim().length > 0
          ? parsed.possibleDuplicateOfTitle.trim()
          : null,
    };
  } catch {
    return null;
  }
}

function spotToDetail(spot: SpotDto): SpotDetailItem {
  return {
    id: spot.id,
    title: spot.title,
    locationLabel: spot.locationLabel,
    category: spot.category,
    priceTier: spot.priceTier,
    briefDescription: spot.briefDescription,
    detailedDescription: spot.detailedDescription,
    tags: spot.tags ?? [],
    sourceUrl: spot.sourceUrl,
    latitude: spot.latitude,
    longitude: spot.longitude,
    searchName: spot.searchName,
    photoUrls: spot.photoUrls,
  };
}

export function SpotsAndModerationView({
  boardId,
  boardCategory,
  currentTelegramId,
  isAdmin,
  isActive,
  onError,
  onNotice,
}: SpotsAndModerationViewProps) {
  const queryClient = useQueryClient();
  const [statusFilter, setStatusFilter] = useState<'All' | SpotStatus>('All');
  const [searchInput, setSearchInput] = useState('');
  const [searchQuery, setSearchQuery] = useState('');
  const [showAddForm, setShowAddForm] = useState(false);

  const [inspecting, setInspecting] = useState<SpotDetailItem | null>(null);
  const [editing, setEditing] = useState<{ spot: SpotDto; mode: 'edit' | 'moderate' } | null>(null);
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setSearchQuery(searchInput.trim());
    }, 300);
    return () => window.clearTimeout(timer);
  }, [searchInput]);

  const spotsQuery = useQuery({
    queryKey: ['spots', boardId, statusFilter, searchQuery],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}/spots', {
        params: {
          path: { boardId },
          query: {
            status: statusFilter === 'All' ? undefined : statusFilter,
            q: searchQuery || undefined,
            limit: 50,
          },
        },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось загрузить места.'));
      }
      return response.data.items;
    },
  });

  const moderateMutation = useMutation({
    mutationFn: async ({ spotId, approve }: { spotId: string; approve: boolean }) => {
      const response = await apiClient.POST('/api/boards/{boardId}/spots/{spotId}/moderate', {
        params: { path: { boardId, spotId } },
        body: { approve },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось выполнить модерацию.'));
      }
      return response.data;
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots-pending-count', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка модерации.');
    },
  });

  const deleteMutation = useMutation({
    mutationFn: async (spotId: string) => {
      const response = await apiClient.DELETE('/api/boards/{boardId}/spots/{spotId}', {
        params: { path: { boardId, spotId } },
      });
      if (response.error) {
        throw new Error(extractApiError(response.error, 'Не удалось удалить место.'));
      }
    },
    onSuccess: () => {
      setConfirmDeleteId(null);
      onNotice('Место удалено.');
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots-pending-count', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['myvotes', boardId] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка удаления места.');
    },
  });

  const retryMutation = useMutation({
    mutationFn: async (spotId: string) => {
      const response = await apiClient.POST('/api/boards/{boardId}/spots/{spotId}/retry-enrichment', {
        params: { path: { boardId, spotId } },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось повторить обогащение.'));
      }
      return response.data;
    },
    onSuccess: () => {
      onNotice('Задача повторного AI-обогащения поставлена в очередь.');
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка повторного запуска.');
    },
  });

  const reEnrichMutation = useMutation({
    mutationFn: async (spotId: string) => {
      const response = await apiClient.POST('/api/boards/{boardId}/spots/{spotId}/re-enrich', {
        params: { path: { boardId, spotId } },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось запустить обновление AI.'));
      }
      return response.data;
    },
    onSuccess: () => {
      onNotice('Место отправлено на повторное AI-обогащение.');
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка повторного обогащения.');
    },
  });

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between gap-2">
        <div className="flex flex-wrap gap-1.5">
          {(['All', 'PendingApproval', 'PendingEnrichment', 'Approved', 'Rejected'] as const).map((status) => (
            <button
              key={status}
              type="button"
              onClick={() => setStatusFilter(status)}
              className={`rounded-full px-3 py-1 text-[11px] font-semibold ${
                statusFilter === status
                  ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
                  : 'border border-white/10 bg-[var(--sm-surface)] text-[var(--sm-hint)]'
              }`}
            >
              {status === 'All' ? 'Все' : status}
            </button>
          ))}
        </div>

        <button
          type="button"
          disabled={!isActive}
          onClick={() => setShowAddForm((prev) => !prev)}
          className="shrink-0 rounded-xl bg-[var(--sm-accent)] px-3 py-2 text-xs font-semibold text-[var(--sm-accent-text)] disabled:opacity-40"
        >
          {showAddForm ? 'Скрыть' : '+ Место'}
        </button>
      </div>

      <input
        type="search"
        value={searchInput}
        onChange={(e) => setSearchInput(e.target.value)}
        placeholder="Поиск по названию или району..."
        aria-label="Поиск мест"
        className="w-full rounded-xl border border-white/10 bg-[var(--sm-surface)] px-3.5 py-2.5 text-xs text-[var(--sm-text)] outline-none focus:border-indigo-400"
      />

      {showAddForm && (
        <SuggestSpotForm
          boardId={boardId}
          boardCategory={boardCategory}
          onCreated={() => setShowAddForm(false)}
          onCancel={() => setShowAddForm(false)}
          onNotice={onNotice}
          onError={onError}
        />
      )}

      <div className="space-y-3">
        {spotsQuery.isLoading && (
          <p className="py-8 text-center text-xs text-[var(--sm-hint)]">Загрузка мест...</p>
        )}

        {!spotsQuery.isLoading && spotsQuery.data?.length === 0 && (
          <div className="rounded-2xl border border-dashed border-white/15 p-8 text-center text-xs text-[var(--sm-hint)]">
            Места не найдены.
          </div>
        )}

        {spotsQuery.data?.map((spot: SpotDto) => {
          const duplicate = parseDuplicateInfo(spot.metadata);
          const canEdit =
            isActive &&
            (isAdmin || (currentTelegramId !== undefined && spot.createdBy === currentTelegramId && spot.status !== 'Approved'));

          return (
            <article
              key={spot.id}
              onClick={() => setInspecting(spotToDetail(spot))}
              className="cursor-pointer rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-4 transition hover:border-indigo-400/50"
            >
              <div className="flex items-start gap-3">
                {spot.thumbUrls[0] && (
                  <img
                    src={spot.thumbUrls[0]}
                    alt={spot.title}
                    className="h-16 w-16 shrink-0 rounded-xl object-cover"
                  />
                )}
                <div className="min-w-0 flex-1">
                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0">
                      <h4 className="truncate text-sm font-bold">{spot.title}</h4>
                      {spot.locationLabel && (
                        <p className="truncate text-xs text-[var(--sm-hint)]">{spot.locationLabel}</p>
                      )}
                    </div>
                    <span className="shrink-0 rounded-full bg-white/10 px-2.5 py-0.5 text-[10px] font-semibold">
                      {spot.status}
                    </span>
                  </div>
                  <p className="mt-1.5 line-clamp-2 text-xs text-[var(--sm-text)]/90">
                    {spot.briefDescription}
                  </p>
                </div>
              </div>

              {duplicate && (
                <p className="mt-2 rounded-lg bg-amber-500/15 px-2.5 py-1 text-[11px] text-amber-300">
                  Возможный дубликат: «{duplicate.title ?? duplicate.id.slice(0, 8)}»
                </p>
              )}

              {spot.enrichmentError && (
                <div
                  onClick={(e) => e.stopPropagation()}
                  className="mt-2 space-y-2 rounded-xl border border-rose-500/30 bg-rose-500/10 p-2.5"
                >
                  <p className="text-[11px] text-rose-300">{spot.enrichmentError}</p>
                  <button
                    type="button"
                    disabled={retryMutation.isPending}
                    onClick={() => retryMutation.mutate(spot.id)}
                    className="rounded-lg bg-rose-500/20 px-2.5 py-1 text-[11px] font-semibold text-rose-200 hover:bg-rose-500/30"
                  >
                    Повторить обогащение
                  </button>
                </div>
              )}

              {(canEdit || (isAdmin && isActive)) && (
                <div
                  onClick={(e) => e.stopPropagation()}
                  className="mt-3 flex flex-wrap items-center gap-2"
                >
                  {canEdit && (
                    <button
                      type="button"
                      onClick={() => setEditing({ spot, mode: 'edit' })}
                      className="rounded-lg bg-white/10 px-2.5 py-1.5 text-[11px] font-semibold hover:bg-white/20"
                    >
                      ✏️ Изменить
                    </button>
                  )}

                  {isAdmin && isActive && spot.status !== 'PendingEnrichment' && (
                    <button
                      type="button"
                      disabled={reEnrichMutation.isPending}
                      onClick={() => reEnrichMutation.mutate(spot.id)}
                      className="rounded-lg bg-indigo-500/15 px-2.5 py-1.5 text-[11px] font-semibold text-indigo-200 hover:bg-indigo-500/25 disabled:opacity-50"
                    >
                      ✨ Обновить AI
                    </button>
                  )}

                  {isAdmin && isActive && confirmDeleteId !== spot.id && (
                    <button
                      type="button"
                      onClick={() => setConfirmDeleteId(spot.id)}
                      className="rounded-lg bg-rose-500/15 px-2.5 py-1.5 text-[11px] font-semibold text-rose-300 hover:bg-rose-500/25"
                    >
                      🗑️ Удалить
                    </button>
                  )}

                  {isAdmin && isActive && confirmDeleteId === spot.id && (
                    <div className="flex items-center gap-1.5">
                      <button
                        type="button"
                        disabled={deleteMutation.isPending}
                        onClick={() => deleteMutation.mutate(spot.id)}
                        className="rounded-lg bg-rose-600 px-2.5 py-1.5 text-[11px] font-bold text-white"
                      >
                        Точно удалить?
                      </button>
                      <button
                        type="button"
                        onClick={() => setConfirmDeleteId(null)}
                        className="rounded-lg bg-white/10 px-2.5 py-1.5 text-[11px] font-semibold"
                      >
                        Отмена
                      </button>
                    </div>
                  )}
                </div>
              )}

              {isAdmin && spot.status === 'PendingApproval' && isActive && (
                <div
                  onClick={(e) => e.stopPropagation()}
                  className="mt-2.5 flex flex-wrap gap-2"
                >
                  <button
                    type="button"
                    disabled={moderateMutation.isPending}
                    onClick={() => moderateMutation.mutate({ spotId: spot.id, approve: true })}
                    className="flex-1 rounded-xl bg-emerald-500/20 py-2 text-xs font-bold text-emerald-300 hover:bg-emerald-500/30"
                  >
                    Одобрить
                  </button>
                  <button
                    type="button"
                    onClick={() => setEditing({ spot, mode: 'moderate' })}
                    className="flex-1 rounded-xl bg-indigo-500/20 py-2 text-xs font-bold text-indigo-200 hover:bg-indigo-500/30"
                  >
                    Править и одобрить
                  </button>
                  <button
                    type="button"
                    disabled={moderateMutation.isPending}
                    onClick={() => moderateMutation.mutate({ spotId: spot.id, approve: false })}
                    className="flex-1 rounded-xl bg-rose-500/20 py-2 text-xs font-bold text-rose-300 hover:bg-rose-500/30"
                  >
                    Отклонить
                  </button>
                </div>
              )}
            </article>
          );
        })}
      </div>

      {inspecting && (
        <SpotDetailModal spot={inspecting} onClose={() => setInspecting(null)} />
      )}

      {editing && (
        <SpotEditModal
          boardId={boardId}
          spot={editing.spot}
          mode={editing.mode}
          onClose={() => setEditing(null)}
          onNotice={onNotice}
          onError={onError}
        />
      )}
    </div>
  );
}
