import { useState, type ChangeEvent, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  uploadSpotPhoto,
  type SpotDto,
  type UpdateSpotRequest,
} from '../api/client';

interface SpotEditModalProps {
  boardId: string;
  spot: SpotDto;
  mode: 'edit' | 'moderate';
  onClose: () => void;
  onNotice: (message: string) => void;
  onError: (message: string) => void;
}

export function SpotEditModal({
  boardId,
  spot,
  mode,
  onClose,
  onNotice,
  onError,
}: SpotEditModalProps) {
  const queryClient = useQueryClient();

  const [title, setTitle] = useState(spot.title);
  const [briefDescription, setBriefDescription] = useState(spot.briefDescription);
  const [detailedDescription, setDetailedDescription] = useState(spot.detailedDescription ?? '');
  const [locationLabel, setLocationLabel] = useState(spot.locationLabel ?? '');
  const [category, setCategory] = useState(spot.category ?? '');
  const [priceTier, setPriceTier] = useState(spot.priceTier ? String(spot.priceTier) : '');
  const [tagsInput, setTagsInput] = useState((spot.tags ?? []).join(', '));
  const [sourceUrl, setSourceUrl] = useState(spot.sourceUrl ?? '');
  const [searchName, setSearchName] = useState(spot.searchName ?? '');
  const [latitude, setLatitude] = useState(spot.latitude !== null && spot.latitude !== undefined ? String(spot.latitude) : '');
  const [longitude, setLongitude] = useState(spot.longitude !== null && spot.longitude !== undefined ? String(spot.longitude) : '');
  const [removedPhotoUrls, setRemovedPhotoUrls] = useState<string[]>([]);
  const [photoUrlInput, setPhotoUrlInput] = useState('');
  const [currentVersion, setCurrentVersion] = useState(spot.version);
  const [photos, setPhotos] = useState<string[]>(spot.photoUrls);

  function buildPayload(): UpdateSpotRequest | null {
    const trimmedTitle = title.trim();
    const trimmedBrief = briefDescription.trim();
    if (!trimmedTitle || !trimmedBrief) {
      onError('Название и краткое описание обязательны.');
      return null;
    }

    const latRaw = latitude.trim();
    const lonRaw = longitude.trim();
    let parsedLat: number | null = null;
    let parsedLon: number | null = null;

    if (latRaw || lonRaw) {
      parsedLat = Number.parseFloat(latRaw);
      parsedLon = Number.parseFloat(lonRaw);
      if (!Number.isFinite(parsedLat) || !Number.isFinite(parsedLon)) {
        onError('Введите обе координаты корректно или оставьте оба поля пустыми.');
        return null;
      }
    }

    const tags = tagsInput
      .split(',')
      .map((t) => t.trim())
      .filter((t) => t.length > 0);

    return {
      title: trimmedTitle,
      briefDescription: trimmedBrief,
      detailedDescription: detailedDescription.trim() || null,
      locationLabel: locationLabel.trim() || null,
      category: category.trim() || null,
      priceTier: priceTier ? Number.parseInt(priceTier, 10) : null,
      tags,
      sourceUrl: sourceUrl.trim() || null,
      latitude: parsedLat,
      longitude: parsedLon,
      searchName: searchName.trim() || null,
      version: currentVersion,
      removePhotoUrls: removedPhotoUrls.length > 0 ? removedPhotoUrls : null,
    };
  }

  const saveMutation = useMutation({
    mutationFn: async (payload: UpdateSpotRequest) => {
      if (mode === 'moderate') {
        const response = await apiClient.POST('/api/boards/{boardId}/spots/{spotId}/moderate', {
          params: { path: { boardId, spotId: spot.id } },
          body: { approve: true, edits: payload },
        });
        if (response.error || !response.data) {
          throw new Error(extractApiError(response.error, 'Не удалось одобрить место.'));
        }
        return response.data;
      }

      const response = await apiClient.PATCH('/api/boards/{boardId}/spots/{spotId}', {
        params: { path: { boardId, spotId: spot.id } },
        body: payload,
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось сохранить изменения.'));
      }
      return response.data;
    },
    onSuccess: () => {
      onNotice(mode === 'moderate' ? 'Место отредактировано и одобрено.' : 'Изменения сохранены.');
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['spots-pending-count', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['deck', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['matches', boardId] });
      void queryClient.invalidateQueries({ queryKey: ['consensus', boardId] });
      onClose();
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка сохранения места.');
    },
  });

  async function refreshSpotVersion() {
    const response = await apiClient.GET('/api/boards/{boardId}/spots', {
      params: { path: { boardId }, query: { limit: 50 } },
    });
    const latest = response.data?.items.find((item) => item.id === spot.id);
    if (latest) {
      setCurrentVersion(latest.version);
      setPhotos(latest.photoUrls);
    }
  }

  const uploadFileMutation = useMutation({
    mutationFn: async (file: File) => uploadSpotPhoto(boardId, spot.id, file),
    onSuccess: async (uploaded) => {
      setPhotos((prev) => (prev.includes(uploaded.photoUrl) ? prev : [...prev, uploaded.photoUrl]));
      await refreshSpotVersion();
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      onNotice('Фото добавлено.');
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Не удалось загрузить фото.');
    },
  });

  const importUrlMutation = useMutation({
    mutationFn: async (url: string) => {
      const response = await apiClient.POST('/api/boards/{boardId}/spots/{spotId}/photos/from-url', {
        params: { path: { boardId, spotId: spot.id } },
        body: { url },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось импортировать фото по URL.'));
      }
      return response.data;
    },
    onSuccess: async (uploaded) => {
      setPhotoUrlInput('');
      setPhotos((prev) => (prev.includes(uploaded.photoUrl) ? prev : [...prev, uploaded.photoUrl]));
      await refreshSpotVersion();
      void queryClient.invalidateQueries({ queryKey: ['spots', boardId] });
      onNotice('Фото импортировано и сжато в WebP.');
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка импорта фото по URL.');
    },
  });

  function toggleRemovePhoto(url: string) {
    setRemovedPhotoUrls((prev) =>
      prev.includes(url) ? prev.filter((item) => item !== url) : [...prev, url],
    );
  }

  function handleFileChange(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0];
    if (file) {
      uploadFileMutation.mutate(file);
    }
    e.target.value = '';
  }

  function handleSubmit(e: FormEvent) {
    e.preventDefault();
    const payload = buildPayload();
    if (payload) {
      saveMutation.mutate(payload);
    }
  }

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="spot-edit-title"
      className="fixed inset-0 z-50 flex items-end justify-center bg-black/70 p-0 sm:items-center sm:p-4"
    >
      <form
        onSubmit={handleSubmit}
        className="max-h-[92dvh] w-full max-w-lg space-y-3 overflow-y-auto rounded-t-3xl border border-white/10 bg-[var(--sm-surface)] p-5 sm:rounded-3xl"
      >
        <div className="flex items-center justify-between pb-1">
          <h2 id="spot-edit-title" className="text-base font-bold">
            {mode === 'moderate' ? 'Править и одобрить' : 'Редактировать место'}
          </h2>
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg px-2.5 py-1 text-sm text-[var(--sm-hint)] hover:bg-white/10"
          >
            ✕
          </button>
        </div>

        <input
          type="text"
          value={title}
          onChange={(e) => setTitle(e.target.value)}
          required
          placeholder="Название"
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)]"
        />

        <textarea
          value={briefDescription}
          onChange={(e) => setBriefDescription(e.target.value)}
          required
          rows={2}
          placeholder="Краткое описание"
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)]"
        />

        <textarea
          value={detailedDescription}
          onChange={(e) => setDetailedDescription(e.target.value)}
          rows={3}
          placeholder="Подробное описание (опционально)"
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
        />

        <div className="grid grid-cols-2 gap-2.5">
          <input
            type="text"
            value={locationLabel}
            onChange={(e) => setLocationLabel(e.target.value)}
            placeholder="Район / город"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
          />
          <input
            type="text"
            value={category}
            onChange={(e) => setCategory(e.target.value)}
            placeholder="Категория"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
          />
          <select
            value={priceTier}
            onChange={(e) => setPriceTier(e.target.value)}
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
          >
            <option value="">Цена не указана</option>
            <option value="1">$</option>
            <option value="2">$$</option>
            <option value="3">$$$</option>
            <option value="4">$$$$</option>
          </select>
          <input
            type="text"
            value={searchName}
            onChange={(e) => setSearchName(e.target.value)}
            placeholder="Запрос для карт"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
          />
        </div>

        <input
          type="text"
          value={tagsInput}
          onChange={(e) => setTagsInput(e.target.value)}
          placeholder="Теги через запятую (например, cafe, cozy)"
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
        />

        <input
          type="url"
          value={sourceUrl}
          onChange={(e) => setSourceUrl(e.target.value)}
          placeholder="Ссылка на источник https://..."
          className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
        />

        <div className="grid grid-cols-2 gap-2.5">
          <input
            type="text"
            value={latitude}
            onChange={(e) => setLatitude(e.target.value)}
            placeholder="Широта (lat)"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
          />
          <input
            type="text"
            value={longitude}
            onChange={(e) => setLongitude(e.target.value)}
            placeholder="Долгота (lon)"
            className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-xs text-[var(--sm-text)]"
          />
        </div>

        <div className="space-y-2 rounded-2xl border border-white/10 bg-black/20 p-3">
          <p className="text-xs font-semibold">Фото ({photos.length})</p>
          {photos.length > 0 && (
            <div className="flex flex-wrap gap-2">
              {photos.map((url) => {
                const markedForRemoval = removedPhotoUrls.includes(url);
                return (
                  <div key={url} className="relative">
                    <img
                      src={url}
                      alt=""
                      className={`h-16 w-16 rounded-xl object-cover ${markedForRemoval ? 'opacity-30 grayscale' : ''}`}
                    />
                    <button
                      type="button"
                      onClick={() => toggleRemovePhoto(url)}
                      className={`absolute -right-1 -top-1 rounded-full px-1.5 py-0.5 text-[10px] font-bold ${
                        markedForRemoval ? 'bg-emerald-600 text-white' : 'bg-rose-600 text-white'
                      }`}
                    >
                      {markedForRemoval ? '↩' : '✕'}
                    </button>
                  </div>
                );
              })}
            </div>
          )}

          <div className="flex gap-2">
            <input
              type="url"
              value={photoUrlInput}
              onChange={(e) => setPhotoUrlInput(e.target.value)}
              placeholder="Добавить фото по HTTPS URL"
              className="flex-1 rounded-xl border border-white/10 bg-black/30 px-2.5 py-1.5 text-xs text-[var(--sm-text)]"
            />
            <button
              type="button"
              disabled={!photoUrlInput.trim() || importUrlMutation.isPending}
              onClick={() => importUrlMutation.mutate(photoUrlInput.trim())}
              className="rounded-xl bg-white/10 px-3 py-1.5 text-[11px] font-semibold hover:bg-white/20 disabled:opacity-40"
            >
              {importUrlMutation.isPending ? '...' : 'URL'}
            </button>
          </div>

          <label className="inline-block cursor-pointer rounded-xl bg-white/10 px-3 py-1.5 text-[11px] font-semibold hover:bg-white/20">
            {uploadFileMutation.isPending ? 'Загрузка...' : '+ Загрузить файл'}
            <input
              type="file"
              accept="image/jpeg,image/png,image/webp,image/avif"
              onChange={handleFileChange}
              disabled={uploadFileMutation.isPending}
              className="hidden"
            />
          </label>
        </div>

        <button
          type="submit"
          disabled={saveMutation.isPending}
          className="w-full rounded-xl bg-[var(--sm-accent)] py-2.5 text-sm font-semibold text-[var(--sm-accent-text)] disabled:opacity-50"
        >
          {saveMutation.isPending
            ? 'Сохраняем...'
            : mode === 'moderate'
              ? 'Сохранить и одобрить'
              : 'Сохранить изменения'}
        </button>
      </form>
    </div>
  );
}
