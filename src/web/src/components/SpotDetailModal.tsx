import { useEffect, useRef, useState, type TouchEvent } from 'react';
import type { VoteValue } from '../api/client';
import { getMediaLinkInfo, MediaLinkIcon } from '../lib/mediaLinks';
import { buildGoogleMapsUrl, openExternalLink, triggerHaptic } from '../lib/telegram';

export interface SpotDetailItem {
  id: string;
  title: string;
  locationLabel?: string | null;
  category?: string | null;
  priceTier?: number | null;
  briefDescription: string;
  detailedDescription?: string | null;
  tags?: string[] | null;
  sourceUrl?: string | null;
  latitude?: number | null;
  longitude?: number | null;
  searchName?: string | null;
  photoUrls: string[];
}

interface SpotDetailModalProps {
  spot: SpotDetailItem;
  currentVote?: VoteValue | null;
  isActive?: boolean;
  onClose: () => void;
  onChangeVote?: (newVote: VoteValue | 'clear') => Promise<void>;
}

const VOTE_BADGE: Record<VoteValue, { label: string; className: string }> = {
  Yes: {
    label: '✓ ДА',
    className: 'border-emerald-400/50 bg-emerald-500/20 text-emerald-200',
  },
  Maybe: {
    label: '? МОЖЕТ',
    className: 'border-amber-400/50 bg-amber-500/20 text-amber-200',
  },
  No: {
    label: '✕ НЕТ',
    className: 'border-rose-400/50 bg-rose-500/20 text-rose-200',
  },
};

export function SpotDetailModal({
  spot,
  currentVote = null,
  isActive = true,
  onClose,
  onChangeVote,
}: SpotDetailModalProps) {
  const [photoIndex, setPhotoIndex] = useState(0);
  const [showVotePicker, setShowVotePicker] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const dragStartYRef = useRef<number | null>(null);

  useEffect(() => {
    setPhotoIndex(0);
    setShowVotePicker(false);
  }, [spot.id]);

  useEffect(() => {
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        if (showVotePicker) {
          setShowVotePicker(false);
        } else {
          onClose();
        }
      }
    };

    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.body.style.overflow = previousOverflow;
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [onClose, showVotePicker]);

  function handleTouchStart(e: TouchEvent<HTMLDivElement>) {
    dragStartYRef.current = e.touches[0].clientY;
  }

  function handleTouchEnd(e: TouchEvent<HTMLDivElement>) {
    if (dragStartYRef.current === null) {
      return;
    }
    const dy = e.changedTouches[0].clientY - dragStartYRef.current;
    dragStartYRef.current = null;
    if (dy > 80) {
      onClose();
    }
  }

  async function handleSelectVote(choice: VoteValue | 'clear') {
    if (!onChangeVote || submitting) {
      return;
    }

    setSubmitting(true);
    try {
      await onChangeVote(choice);
      triggerHaptic(choice === 'clear' ? 'light' : 'success');
      setShowVotePicker(false);
      onClose();
    } finally {
      setSubmitting(false);
    }
  }

  const photos = spot.photoUrls;
  const activePhoto = photos[photoIndex] ?? null;
  const tags = spot.tags ?? [];
  const mediaInfo = spot.sourceUrl ? getMediaLinkInfo(spot.sourceUrl) : null;
  const hasCoords = typeof spot.latitude === 'number' && typeof spot.longitude === 'number';
  const mapUrl = buildGoogleMapsUrl(spot.title, spot.latitude, spot.longitude, spot.searchName);
  const badge = currentVote ? VOTE_BADGE[currentVote] : null;

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-label={spot.title}
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          onClose();
        }
      }}
      className="fixed inset-0 z-50 flex items-end justify-center bg-black/75 sm:items-center sm:p-4"
    >
      <div
        onTouchStart={handleTouchStart}
        onTouchEnd={handleTouchEnd}
        className="relative flex max-h-[90dvh] w-full max-w-lg flex-col overflow-hidden rounded-t-3xl border border-white/10 bg-[var(--sm-surface)] shadow-2xl sm:rounded-3xl"
      >
        <div className="mx-auto mt-2.5 h-1.5 w-10 shrink-0 rounded-full bg-white/20 sm:hidden" />

        <div className="relative mt-2 aspect-[16/10] w-full shrink-0 overflow-hidden bg-gradient-to-br from-indigo-900/70 via-zinc-900 to-fuchsia-900/60 sm:mt-0">
          {activePhoto ? (
            <img
              src={activePhoto}
              alt={spot.title}
              className="h-full w-full object-cover"
            />
          ) : (
            <div className="flex h-full w-full flex-col items-center justify-center p-6 text-center">
              {spot.category && (
                <span className="rounded-full bg-white/10 px-3 py-1 text-xs font-semibold">
                  {spot.category}
                </span>
              )}
              <span className="mt-2 text-lg font-bold text-white/90">{spot.title}</span>
            </div>
          )}

          {photos.length > 1 && (
            <>
              <div className="pointer-events-none absolute inset-x-3 top-2 flex gap-1">
                {photos.map((url, idx) => (
                  <span
                    key={url}
                    className={`h-1 flex-1 rounded-full ${idx === photoIndex ? 'bg-white' : 'bg-white/30'}`}
                  />
                ))}
              </div>
              <button
                type="button"
                aria-label="Предыдущее фото"
                onClick={() => setPhotoIndex((i) => (i > 0 ? i - 1 : photos.length - 1))}
                className="absolute inset-y-0 left-0 w-1/3"
              />
              <button
                type="button"
                aria-label="Следующее фото"
                onClick={() => setPhotoIndex((i) => (i + 1) % photos.length)}
                className="absolute inset-y-0 right-0 w-1/3"
              />
            </>
          )}

          {onChangeVote && isActive && (
            <button
              type="button"
              onClick={() => setShowVotePicker(true)}
              className="absolute left-3 top-3 rounded-full border border-white/20 bg-black/65 px-3 py-1.5 text-xs font-semibold text-white backdrop-blur transition hover:bg-black/80"
            >
              🔄 Передумать
            </button>
          )}

          {badge && (
            <span
              className={`absolute bottom-3 left-3 rounded-full border px-2.5 py-1 text-[11px] font-bold backdrop-blur ${badge.className}`}
            >
              {badge.label}
            </span>
          )}

          <button
            type="button"
            aria-label="Закрыть"
            onClick={onClose}
            className="absolute right-3 top-3 flex h-8 w-8 items-center justify-center rounded-full bg-black/65 text-sm font-bold text-white backdrop-blur transition hover:bg-black/85"
          >
            ✕
          </button>
        </div>

        <div className="flex-1 space-y-4 overflow-y-auto p-5">
          <div className="flex items-start justify-between gap-3">
            <div className="min-w-0 flex-1">
              <h2 className="text-xl font-extrabold leading-tight">{spot.title}</h2>
              <div className="mt-1 flex flex-wrap items-center gap-2 text-xs text-[var(--sm-hint)]">
                {spot.locationLabel && <span>📍 {spot.locationLabel}</span>}
                {spot.category && (
                  <span className="rounded-full bg-white/10 px-2 py-0.5 text-[11px]">
                    {spot.category}
                  </span>
                )}
              </div>
            </div>
            {spot.priceTier && (
              <span className="shrink-0 rounded-lg bg-white/10 px-2.5 py-1 text-xs font-semibold text-emerald-300">
                {'$'.repeat(spot.priceTier)}
              </span>
            )}
          </div>

          {tags.length > 0 && (
            <div className="flex flex-wrap gap-1.5">
              {tags.map((tag) => (
                <span
                  key={tag}
                  className="rounded-full bg-white/10 px-2.5 py-0.5 text-[11px] text-[var(--sm-hint)]"
                >
                  #{tag}
                </span>
              ))}
            </div>
          )}

          {spot.briefDescription && (
            <p className="text-sm leading-relaxed text-[var(--sm-text)]/95">
              {spot.briefDescription}
            </p>
          )}

          {spot.detailedDescription && (
            <div className="rounded-2xl border border-white/10 bg-black/20 p-3.5">
              <div className="text-[11px] font-semibold uppercase tracking-wider text-[var(--sm-hint)]">
                Подробнее
              </div>
              <p className="mt-1.5 whitespace-pre-line text-xs leading-relaxed text-[var(--sm-text)]/90">
                {spot.detailedDescription}
              </p>
            </div>
          )}

          <div className="space-y-2">
            {spot.sourceUrl && mediaInfo && (
              <button
                type="button"
                onClick={() => openExternalLink(spot.sourceUrl!)}
                className="flex w-full items-center justify-between rounded-xl border border-white/10 bg-black/25 px-3.5 py-2.5 text-left text-xs font-medium text-[var(--sm-text)] transition hover:bg-white/10"
              >
                <span className="flex items-center gap-2">
                  <MediaLinkIcon type={mediaInfo.type} size={16} />
                  <span>{mediaInfo.actionText}</span>
                </span>
                <span aria-hidden="true">↗</span>
              </button>
            )}

            <button
              type="button"
              onClick={() => openExternalLink(mapUrl)}
              className="flex w-full items-center justify-between rounded-xl border border-white/10 bg-black/25 px-3.5 py-2.5 text-left text-xs font-medium text-[var(--sm-text)] transition hover:bg-white/10"
            >
              <span className="truncate">
                📍{' '}
                {hasCoords
                  ? `${spot.latitude!.toFixed(4)}, ${spot.longitude!.toFixed(4)}`
                  : 'Открыть на карте'}
              </span>
              <span aria-hidden="true">↗</span>
            </button>

            {spot.searchName && (
              <button
                type="button"
                onClick={() =>
                  openExternalLink(
                    `https://www.google.com/search?q=${encodeURIComponent(spot.searchName!)}`,
                  )
                }
                className="flex w-full items-center justify-between rounded-xl border border-white/10 bg-black/25 px-3.5 py-2.5 text-left text-xs font-medium text-[var(--sm-text)] transition hover:bg-white/10"
              >
                <span className="truncate">🔍 {spot.searchName}</span>
                <span aria-hidden="true">↗</span>
              </button>
            )}
          </div>
        </div>
      </div>

      {showVotePicker && onChangeVote && (
        <div
          role="dialog"
          aria-modal="true"
          aria-label="Изменить голос"
          onClick={(e) => {
            if (e.target === e.currentTarget && !submitting) {
              setShowVotePicker(false);
            }
          }}
          className="fixed inset-0 z-[60] flex items-center justify-center bg-black/75 p-4"
        >
          <div className="w-full max-w-xs space-y-3 rounded-3xl border border-white/10 bg-[var(--sm-surface)] p-5 text-center shadow-2xl">
            <h3 className="text-lg font-bold">Передумали?</h3>
            <p className="text-xs text-[var(--sm-hint)]">
              Выберите новый статус для <strong>«{spot.title}»</strong>:
            </p>

            <div className="space-y-2 pt-1">
              <button
                type="button"
                disabled={submitting}
                onClick={() => void handleSelectVote('Yes')}
                className={`flex w-full items-center justify-between rounded-xl border px-3.5 py-2.5 text-sm font-semibold transition disabled:opacity-50 ${
                  currentVote === 'Yes'
                    ? 'border-emerald-400 bg-emerald-500/20 text-emerald-200'
                    : 'border-white/10 bg-black/25 hover:bg-white/10'
                }`}
              >
                <span>💚 Хочу посетить</span>
                {currentVote === 'Yes' && <span className="text-xs">✓</span>}
              </button>

              <button
                type="button"
                disabled={submitting}
                onClick={() => void handleSelectVote('Maybe')}
                className={`flex w-full items-center justify-between rounded-xl border px-3.5 py-2.5 text-sm font-semibold transition disabled:opacity-50 ${
                  currentVote === 'Maybe'
                    ? 'border-amber-400 bg-amber-500/20 text-amber-200'
                    : 'border-white/10 bg-black/25 hover:bg-white/10'
                }`}
              >
                <span>💛 Возможно</span>
                {currentVote === 'Maybe' && <span className="text-xs">✓</span>}
              </button>

              <button
                type="button"
                disabled={submitting}
                onClick={() => void handleSelectVote('No')}
                className={`flex w-full items-center justify-between rounded-xl border px-3.5 py-2.5 text-sm font-semibold transition disabled:opacity-50 ${
                  currentVote === 'No'
                    ? 'border-rose-400 bg-rose-500/20 text-rose-200'
                    : 'border-white/10 bg-black/25 hover:bg-white/10'
                }`}
              >
                <span>❌ Не интересует</span>
                {currentVote === 'No' && <span className="text-xs">✓</span>}
              </button>

              <button
                type="button"
                disabled={submitting}
                onClick={() => void handleSelectVote('clear')}
                className="w-full rounded-xl border border-white/10 bg-white/5 px-3.5 py-2.5 text-xs font-semibold text-[var(--sm-hint)] transition hover:bg-white/10 hover:text-[var(--sm-text)] disabled:opacity-50"
              >
                ↩️ Вернуть в свайпы
              </button>
            </div>

            <button
              type="button"
              disabled={submitting}
              onClick={() => setShowVotePicker(false)}
              className="w-full pt-1 text-xs text-[var(--sm-hint)] hover:text-[var(--sm-text)]"
            >
              Отмена
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
