import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  uploadSpotPhoto,
  type SpotDto,
  type SpotStatus,
} from '../api/client';

interface SpotsAndModerationViewProps {
  boardId: string;
  isAdmin: boolean;
  isActive: boolean;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}

function parseDuplicateFlag(metadataJson: string): string | null {
  try {
    const parsed = JSON.parse(metadataJson) as Record<string, unknown>;
    return typeof parsed.possibleDuplicateOfSpotId === 'string'
      ? parsed.possibleDuplicateOfSpotId
      : null;
  } catch {
    return null;
  }
}

export function SpotsAndModerationView({
  boardId,
  isAdmin,
  isActive,
  onError,
  onNotice,
}: SpotsAndModerationViewProps) {
  const queryClient = useQueryClient();
  const [statusFilter, setStatusFilter] = useState<'All' | SpotStatus>('All');
  const [showAddForm, setShowAddForm] = useState(false);

  const [title, setTitle] = useState('');
  const [briefDescription, setBriefDescription] = useState('');
  const [locationLabel, setLocationLabel] = useState('');
  const [sourceUrl, setSourceUrl] = useState('');
  const [photoFile, setPhotoFile] = useState<File | null>(null);

  const spotsQuery = useQuery({
    queryKey: ['spots', boardId, statusFilter],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}/spots', {
        params: {
          path: { boardId },
          query: {
            status: statusFilter === 'All' ? undefined : statusFilter,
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

  const createMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.POST('/api/boards/{boardId}/spots', {
        params: { path: { boardId } },
        body: {
          title: title.trim(),
          briefDescription: briefDescription.trim(),
          locationLabel: locationLabel.trim() || null,
          category: null,
          priceTier: null,
          sourceUrl: sourceUrl.trim() || null,
          latitude: null,
          longitude: null,
          tags: null,
        },
      });

      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось добавить место.'));
      }

      if (photoFile) {
        await uploadSpotPhoto(boardId, response.data.id, photoFile);
      }

      return response.data;
    },
    onSuccess: () => {
      setTitle('');
      setBriefDescription('');
      setLocationLabel('');
      setSourceUrl('');
      setPhotoFile(null);
      setShowAddForm(false);
      onNotice('Место добавлено и отправлено на AI-обогащение.');
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка добавления места.');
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
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка модерации.');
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

  function handleSubmit(e: FormEvent) {
    e.preventDefault();
    if (!title.trim() || !briefDescription.trim()) {
      onError('Заполните название и краткое описание места.');
      return;
    }
    createMutation.mutate();
  }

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

      {showAddForm && (
        <form onSubmit={handleSubmit} className="space-y-3 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-4">
          <h3 className="text-sm font-bold">Предложить место</h3>
          <input
            type="text"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            required
            placeholder="Название (например, Kurasu Kyoto)"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
          />
          <textarea
            value={briefDescription}
            onChange={(e) => setBriefDescription(e.target.value)}
            required
            rows={2}
            placeholder="Чем интересно это место?"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
          />
          <div className="grid gap-3 sm:grid-cols-2">
            <input
              type="text"
              value={locationLabel}
              onChange={(e) => setLocationLabel(e.target.value)}
              placeholder="Город / район (опционально)"
              className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
            />
            <input
              type="url"
              value={sourceUrl}
              onChange={(e) => setSourceUrl(e.target.value)}
              placeholder="Ссылка https://... (опционально)"
              className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
            />
          </div>
          <label className="block text-xs text-[var(--sm-hint)]">
            Фото (будет сжато в WebP до 1200px):
            <input
              type="file"
              accept="image/jpeg,image/png,image/webp,image/avif"
              onChange={(e) => setPhotoFile(e.target.files?.[0] ?? null)}
              className="mt-1 block w-full text-xs text-[var(--sm-text)] file:mr-3 file:rounded-lg file:border-0 file:bg-white/10 file:px-3 file:py-1.5 file:text-xs file:font-semibold"
            />
          </label>
          <button
            type="submit"
            disabled={createMutation.isPending}
            className="w-full rounded-xl bg-[var(--sm-accent)] px-4 py-2.5 text-sm font-semibold text-[var(--sm-accent-text)] disabled:opacity-50"
          >
            {createMutation.isPending ? 'Сохраняем...' : 'Добавить место'}
          </button>
        </form>
      )}

      <div className="space-y-3">
        {spotsQuery.isLoading && (
          <p className="py-8 text-center text-xs text-[var(--sm-hint)]">Загрузка мест...</p>
        )}

        {spotsQuery.data?.map((spot: SpotDto) => {
          const duplicateId = parseDuplicateFlag(spot.metadata);
          return (
            <article key={spot.id} className="rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-4">
              <div className="flex items-start justify-between gap-2">
                <div>
                  <h4 className="text-sm font-bold">{spot.title}</h4>
                  {spot.locationLabel && (
                    <p className="text-xs text-[var(--sm-hint)]">{spot.locationLabel}</p>
                  )}
                </div>
                <span className="rounded-full bg-white/10 px-2.5 py-0.5 text-[10px] font-semibold">
                  {spot.status}
                </span>
              </div>

              <p className="mt-2 text-xs text-[var(--sm-text)]/90">{spot.briefDescription}</p>

              {duplicateId && (
                <p className="mt-2 rounded-lg bg-amber-500/15 px-2.5 py-1 text-[11px] text-amber-300">
                  Возможный дубликат существующего места ({duplicateId.slice(0, 8)}...)
                </p>
              )}

              {spot.enrichmentError && (
                <div className="mt-2 space-y-2 rounded-xl border border-rose-500/30 bg-rose-500/10 p-2.5">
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

              {isAdmin && spot.status === 'PendingApproval' && isActive && (
                <div className="mt-3 flex gap-2">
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
    </div>
  );
}
