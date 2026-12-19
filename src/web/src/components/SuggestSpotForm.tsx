import { useEffect, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  uploadSpotPhoto,
  type DuplicateCandidateDto,
} from '../api/client';
import { getMergedCategoryPresets, getMergedTagPresets } from '../lib/categoryPresets';
import { getMediaLinkInfo, MediaLinkIcon } from '../lib/mediaLinks';
import { DuplicatesModal } from './DuplicatesModal';

interface SuggestSpotFormProps {
  boardId: string;
  boardCategory: string;
  onCreated: () => void;
  onCancel: () => void;
  onNotice: (message: string) => void;
  onError: (message: string) => void;
}

const BRIEF_LIMIT = 500;
const MAX_TAGS = 8;

export function SuggestSpotForm({
  boardId,
  boardCategory,
  onCreated,
  onCancel,
  onNotice,
  onError,
}: SuggestSpotFormProps) {
  const queryClient = useQueryClient();

  const [title, setTitle] = useState('');
  const [briefDescription, setBriefDescription] = useState('');
  const [detailedDescription, setDetailedDescription] = useState('');
  const [locationLabel, setLocationLabel] = useState('');
  const [category, setCategory] = useState('');
  const [priceTier, setPriceTier] = useState<number | null>(null);
  const [sourceUrl, setSourceUrl] = useState('');
  const [searchName, setSearchName] = useState('');
  const [latitude, setLatitude] = useState<number | null>(null);
  const [longitude, setLongitude] = useState<number | null>(null);

  const [tags, setTags] = useState<string[]>([]);
  const [customTag, setCustomTag] = useState('');
  const [draftPhotoUrls, setDraftPhotoUrls] = useState<string[]>([]);
  const [photoFile, setPhotoFile] = useState<File | null>(null);
  const [photoUrlInput, setPhotoUrlInput] = useState('');
  const [usedAiDraft, setUsedAiDraft] = useState(false);

  const [duplicates, setDuplicates] = useState<DuplicateCandidateDto[]>([]);
  const [duplicatesModalOpen, setDuplicatesModalOpen] = useState(false);
  const [aiDupChecked, setAiDupChecked] = useState(false);

  const facetsQuery = useQuery({
    queryKey: ['spots-facets', boardId],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards/{boardId}/spots/facets', {
        params: { path: { boardId } },
      });
      if (response.error || !response.data) {
        return { categories: [] as string[], tags: [] as string[] };
      }
      return response.data;
    },
  });

  const categorySuggestions = getMergedCategoryPresets(boardCategory, facetsQuery.data?.categories);
  const tagSuggestions = getMergedTagPresets(boardCategory, facetsQuery.data?.tags);
  const sourceLinkInfo = sourceUrl.trim() ? getMediaLinkInfo(sourceUrl.trim()) : null;

  useEffect(() => {
    const trimmedTitle = title.trim();
    const trimmedUrl = sourceUrl.trim();
    if (trimmedTitle.length < 3 && trimmedUrl.length < 10) {
      setDuplicates([]);
      setAiDupChecked(false);
      return;
    }

    let cancelled = false;
    const timer = window.setTimeout(() => {
      void (async () => {
        const response = await apiClient.POST('/api/boards/{boardId}/spots/check-duplicates', {
          params: { path: { boardId } },
          body: {
            title: trimmedTitle,
            locationLabel: locationLabel.trim() || null,
            sourceUrl: trimmedUrl || null,
            latitude,
            longitude,
            excludeSpotId: null,
            useAi: false,
          },
        });
        if (!cancelled && response.data) {
          setDuplicates(response.data);
          setAiDupChecked(false);
        }
      })();
    }, 400);

    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [boardId, title, locationLabel, sourceUrl, latitude, longitude]);

  const draftMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.POST('/api/boards/{boardId}/spots/ai-draft', {
        params: { path: { boardId } },
        body: {
          title: title.trim() || null,
          briefDescription: briefDescription.trim() || null,
          sourceUrl: sourceUrl.trim() || null,
          locationLabel: locationLabel.trim() || null,
        },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось получить AI-черновик.'));
      }
      return response.data;
    },
    onSuccess: (draft) => {
      if (draft.title) setTitle(draft.title);
      if (draft.briefDescription) setBriefDescription(draft.briefDescription.slice(0, BRIEF_LIMIT));
      if (draft.detailedDescription) setDetailedDescription(draft.detailedDescription);
      if (draft.locationLabel) setLocationLabel(draft.locationLabel);
      if (draft.category) setCategory(draft.category);
      if (draft.priceTier) setPriceTier(draft.priceTier);
      if (draft.searchName) setSearchName(draft.searchName);
      if (draft.latitude !== null && draft.latitude !== undefined) setLatitude(draft.latitude);
      if (draft.longitude !== null && draft.longitude !== undefined) setLongitude(draft.longitude);
      if (draft.tags.length > 0) setTags(draft.tags.slice(0, MAX_TAGS));
      if (draft.photoUrls.length > 0) setDraftPhotoUrls(draft.photoUrls);
      setUsedAiDraft(true);
      onNotice('Черновик заполнен с AI. Проверьте поля и нажмите «Добавить место».');
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка AI-черновика.');
    },
  });

  const aiDuplicateMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.POST('/api/boards/{boardId}/spots/check-duplicates', {
        params: { path: { boardId } },
        body: {
          title: title.trim(),
          locationLabel: locationLabel.trim() || null,
          sourceUrl: sourceUrl.trim() || null,
          latitude,
          longitude,
          excludeSpotId: null,
          useAi: true,
        },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось выполнить AI-проверку.'));
      }
      return response.data;
    },
    onSuccess: (found) => {
      setDuplicates(found);
      setAiDupChecked(true);
      if (found.length > 0) {
        setDuplicatesModalOpen(true);
      } else {
        onNotice('AI не нашёл дубликатов этого места на доске.');
      }
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка AI-проверки дубликатов.');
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
          category: category.trim() || null,
          priceTier,
          sourceUrl: sourceUrl.trim() || null,
          latitude,
          longitude,
          tags: tags.length > 0 ? tags : null,
          detailedDescription: detailedDescription.trim() || null,
          searchName: searchName.trim() || null,
          photoUrls: draftPhotoUrls.length > 0 ? draftPhotoUrls : null,
          skipAiEnrichment: usedAiDraft,
        },
      });

      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось добавить место.'));
      }

      if (photoFile) {
        await uploadSpotPhoto(boardId, response.data.id, photoFile);
      }

      if (photoUrlInput.trim()) {
        const importResp = await apiClient.POST('/api/boards/{boardId}/spots/{spotId}/photos/from-url', {
          params: { path: { boardId, spotId: response.data.id } },
          body: { url: photoUrlInput.trim() },
        });
        if (importResp.error) {
          onError(extractApiError(importResp.error, 'Место добавлено, но фото по URL не загрузилось.'));
        }
      }

      return response.data;
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots-facets', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots-pending-count', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
      onNotice(
        usedAiDraft
          ? 'Место сохранено по AI-черновику без повторного запуска модели.'
          : 'Место добавлено и отправлено на AI-обогащение.',
      );
      onCreated();
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка добавления места.');
    },
  });

  function toggleTag(tag: string) {
    const normalized = tag.trim().toLowerCase();
    setTags((prev) => {
      if (prev.includes(normalized)) {
        return prev.filter((item) => item !== normalized);
      }
      if (prev.length >= MAX_TAGS) {
        return prev;
      }
      return [...prev, normalized];
    });
  }

  function handleAddCustomTag() {
    const normalized = customTag.trim().replace(/^#+/, '').toLowerCase();
    if (!normalized) {
      return;
    }
    if (!tags.includes(normalized) && tags.length < MAX_TAGS) {
      setTags((prev) => [...prev, normalized]);
    }
    setCustomTag('');
  }

  function handleSubmit(e: FormEvent) {
    e.preventDefault();
    if (!title.trim() || !briefDescription.trim()) {
      onError('Заполните название и краткое описание места.');
      return;
    }
    createMutation.mutate();
  }

  const canRunDraft = Boolean(title.trim() || briefDescription.trim() || sourceUrl.trim());

  return (
    <form
      onSubmit={handleSubmit}
      className="space-y-3 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-4"
    >
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-sm font-bold">Предложить место</h3>
        <button
          type="button"
          disabled={!canRunDraft || draftMutation.isPending}
          onClick={() => draftMutation.mutate()}
          className="rounded-xl bg-indigo-500/20 px-3 py-1.5 text-[11px] font-bold text-indigo-200 hover:bg-indigo-500/30 disabled:opacity-40"
        >
          {draftMutation.isPending ? 'Думаю...' : '✨ Заполнить с AI'}
        </button>
      </div>

      {duplicates.length > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-amber-400/30 bg-amber-500/10 px-3 py-2 text-xs text-amber-200">
          <span>Найдены похожие места: {duplicates.length}</span>
          <button
            type="button"
            onClick={() => setDuplicatesModalOpen(true)}
            className="rounded-lg bg-amber-500/25 px-2.5 py-1 text-[11px] font-bold text-amber-100 hover:bg-amber-500/35"
          >
            Посмотреть ({duplicates.length})
          </button>
        </div>
      )}

      <input
        type="text"
        value={title}
        onChange={(e) => setTitle(e.target.value)}
        required
        placeholder="Название (например, Kurasu Kyoto)"
        className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
      />

      <div className="space-y-1">
        <textarea
          value={briefDescription}
          onChange={(e) => setBriefDescription(e.target.value.slice(0, BRIEF_LIMIT))}
          required
          rows={2}
          placeholder="Чем интересно это место?"
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
        />
        <div className="flex items-center justify-between text-[10px] text-[var(--sm-hint)]">
          <span>{usedAiDraft ? 'Заполнено по AI-черновику' : 'Можно уточнить с помощью AI'}</span>
          <span>
            {briefDescription.length} / {BRIEF_LIMIT}
          </span>
        </div>
      </div>

      <div className="grid gap-2.5 sm:grid-cols-2">
        <input
          type="text"
          value={locationLabel}
          onChange={(e) => setLocationLabel(e.target.value)}
          placeholder="Город / район"
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)] outline-none focus:border-indigo-400"
        />
        <div className="relative">
          <input
            type="url"
            value={sourceUrl}
            onChange={(e) => setSourceUrl(e.target.value)}
            placeholder="Ссылка на карты / Reels / сайт"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)] outline-none focus:border-indigo-400"
          />
          {sourceLinkInfo && (
            <span className="mt-1 inline-flex items-center gap-1 rounded-full bg-white/10 px-2 py-0.5 text-[10px] font-semibold text-indigo-200">
              <MediaLinkIcon type={sourceLinkInfo.type} size={12} />
              {sourceLinkInfo.label}
            </span>
          )}
        </div>
      </div>

      <div className="space-y-1.5">
        <div className="flex items-center justify-between gap-2">
          <input
            type="text"
            value={category}
            onChange={(e) => setCategory(e.target.value)}
            placeholder="Категория места"
            className="flex-1 rounded-xl border border-white/10 bg-black/30 px-3 py-1.5 text-xs text-[var(--sm-text)] outline-none focus:border-indigo-400"
          />
          <div className="flex gap-1">
            {[1, 2, 3, 4].map((tier) => (
              <button
                key={tier}
                type="button"
                onClick={() => setPriceTier((prev) => (prev === tier ? null : tier))}
                className={`rounded-lg px-2 py-1.5 text-[11px] font-bold ${
                  priceTier === tier
                    ? 'bg-emerald-500/25 text-emerald-200'
                    : 'bg-white/10 text-[var(--sm-hint)]'
                }`}
              >
                {'$'.repeat(tier)}
              </button>
            ))}
          </div>
        </div>
        <div className="flex flex-wrap gap-1.5">
          {categorySuggestions.map((preset) => (
            <button
              key={preset}
              type="button"
              onClick={() => setCategory(preset)}
              className={`rounded-full px-2.5 py-0.5 text-[10px] font-semibold ${
                category.toLowerCase() === preset.toLowerCase()
                  ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
                  : 'border border-white/10 bg-black/20 text-[var(--sm-hint)]'
              }`}
            >
              {preset}
            </button>
          ))}
        </div>
      </div>

      <div className="space-y-1.5">
        <div className="flex flex-wrap gap-1.5">
          {tagSuggestions.map((tag) => {
            const active = tags.includes(tag.toLowerCase());
            return (
              <button
                key={tag}
                type="button"
                onClick={() => toggleTag(tag)}
                className={`rounded-full px-2.5 py-0.5 text-[10px] font-semibold ${
                  active
                    ? 'bg-indigo-500/35 text-indigo-100'
                    : 'border border-white/10 bg-black/20 text-[var(--sm-hint)]'
                }`}
              >
                #{tag}
              </button>
            );
          })}
        </div>
        <div className="flex gap-2">
          <input
            type="text"
            value={customTag}
            onChange={(e) => setCustomTag(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                handleAddCustomTag();
              }
            }}
            placeholder={`Свой тег (${tags.length}/${MAX_TAGS})`}
            className="flex-1 rounded-xl border border-white/10 bg-black/30 px-3 py-1.5 text-xs text-[var(--sm-text)]"
          />
          <button
            type="button"
            onClick={handleAddCustomTag}
            className="rounded-xl bg-white/10 px-3 py-1.5 text-[11px] font-semibold hover:bg-white/20"
          >
            + Тег
          </button>
        </div>
      </div>

      {detailedDescription && (
        <textarea
          value={detailedDescription}
          onChange={(e) => setDetailedDescription(e.target.value)}
          rows={2}
          placeholder="Подробное описание"
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
        />
      )}

      {draftPhotoUrls.length > 0 && (
        <div className="flex flex-wrap gap-2">
          {draftPhotoUrls.map((url) => (
            <div key={url} className="relative">
              <img src={url} alt="" className="h-16 w-16 rounded-xl object-cover" />
              <button
                type="button"
                onClick={() => setDraftPhotoUrls((prev) => prev.filter((item) => item !== url))}
                className="absolute -right-1 -top-1 rounded-full bg-rose-600 px-1.5 py-0.5 text-[10px] font-bold text-white"
              >
                ✕
              </button>
            </div>
          ))}
        </div>
      )}

      <div className="grid gap-2 sm:grid-cols-2">
        <label className="block text-[11px] text-[var(--sm-hint)]">
          Загрузить файл (WebP):
          <input
            type="file"
            accept="image/jpeg,image/png,image/webp,image/avif"
            onChange={(e) => setPhotoFile(e.target.files?.[0] ?? null)}
            className="mt-1 block w-full text-[11px] text-[var(--sm-text)] file:mr-2 file:rounded-lg file:border-0 file:bg-white/10 file:px-2.5 file:py-1 file:text-[11px] file:font-semibold"
          />
        </label>
        <label className="block text-[11px] text-[var(--sm-hint)]">
          Или фото по HTTPS URL:
          <input
            type="url"
            value={photoUrlInput}
            onChange={(e) => setPhotoUrlInput(e.target.value)}
            placeholder="https://..."
            className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-2.5 py-1.5 text-xs text-[var(--sm-text)]"
          />
        </label>
      </div>

      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          disabled={title.trim().length < 2 || aiDuplicateMutation.isPending}
          onClick={() => aiDuplicateMutation.mutate()}
          className="rounded-xl border border-white/10 bg-white/5 px-3 py-2 text-xs font-semibold text-[var(--sm-hint)] hover:text-white disabled:opacity-40"
        >
          {aiDuplicateMutation.isPending
            ? 'Проверка...'
            : aiDupChecked
              ? '🤖 Проверено'
              : '🤖 AI-проверка дубликатов'}
        </button>
        <button
          type="submit"
          disabled={createMutation.isPending}
          className="flex-1 rounded-xl bg-[var(--sm-accent)] px-4 py-2.5 text-xs font-bold text-[var(--sm-accent-text)] disabled:opacity-50"
        >
          {createMutation.isPending ? 'Сохраняем...' : 'Добавить место'}
        </button>
        <button
          type="button"
          onClick={onCancel}
          className="rounded-xl bg-white/10 px-3 py-2.5 text-xs font-semibold"
        >
          Отмена
        </button>
      </div>

      {duplicatesModalOpen && (
        <DuplicatesModal
          duplicates={duplicates}
          onClose={() => setDuplicatesModalOpen(false)}
        />
      )}
    </form>
  );
}
