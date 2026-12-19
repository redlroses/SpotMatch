import { useState } from 'react';
import type { DuplicateCandidateDto } from '../api/client';
import { SpotDetailModal, type SpotDetailItem } from './SpotDetailModal';

interface DuplicatesModalProps {
  duplicates: DuplicateCandidateDto[];
  onClose: () => void;
}

function formatReason(candidate: DuplicateCandidateDto): string {
  if (candidate.reason === 'nearby_coordinates') {
    const meters = candidate.distanceMeters !== null && candidate.distanceMeters !== undefined
      ? Math.round(candidate.distanceMeters)
      : null;
    return meters !== null ? `Рядом (~${meters} м)` : 'Рядом по координатам';
  }

  if (candidate.reason === 'ai_semantic') {
    return 'Похоже по смыслу (AI)';
  }

  return `Похожее название (${Math.round(candidate.similarity * 100)}%)`;
}

function candidateToDetail(candidate: DuplicateCandidateDto): SpotDetailItem {
  return {
    id: candidate.spotId,
    title: candidate.title,
    locationLabel: candidate.locationLabel,
    category: candidate.category,
    briefDescription: candidate.briefDescription,
    tags: [],
    photoUrls: candidate.photoUrls,
  };
}

export function DuplicatesModal({ duplicates, onClose }: DuplicatesModalProps) {
  const [inspecting, setInspecting] = useState<SpotDetailItem | null>(null);

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="duplicates-modal-title"
      className="fixed inset-0 z-50 flex items-end justify-center bg-black/70 p-0 sm:items-center sm:p-4"
    >
      <div className="max-h-[85dvh] w-full max-w-lg space-y-3 overflow-y-auto rounded-t-3xl border border-amber-400/25 bg-[var(--sm-surface)] p-5 sm:rounded-3xl">
        <div className="flex items-center justify-between">
          <h2 id="duplicates-modal-title" className="text-base font-bold text-amber-200">
            Возможные дубликаты ({duplicates.length})
          </h2>
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg px-2.5 py-1 text-sm text-[var(--sm-hint)] hover:bg-white/10"
          >
            ✕
          </button>
        </div>

        <p className="text-xs text-[var(--sm-hint)]">
          Проверьте, нет ли этого места уже на доске. Вы всё равно можете сохранить новую карточку, если это разные точки.
        </p>

        <div className="space-y-2.5">
          {duplicates.map((candidate) => (
            <article
              key={candidate.spotId}
              role="button"
              tabIndex={0}
              onClick={() => setInspecting(candidateToDetail(candidate))}
              onKeyDown={(e) => {
                if (e.key === 'Enter' || e.key === ' ') {
                  e.preventDefault();
                  setInspecting(candidateToDetail(candidate));
                }
              }}
              className="flex cursor-pointer gap-3 rounded-2xl border border-white/10 bg-black/25 p-3 transition hover:border-amber-400/50"
            >
              {candidate.thumbUrls[0] ? (
                <img
                  src={candidate.thumbUrls[0]}
                  alt={candidate.title}
                  className="h-14 w-14 shrink-0 rounded-xl object-cover"
                />
              ) : (
                <div className="flex h-14 w-14 shrink-0 items-center justify-center rounded-xl bg-amber-500/15 text-base">
                  📍
                </div>
              )}

              <div className="min-w-0 flex-1">
                <div className="flex items-start justify-between gap-2">
                  <h3 className="truncate text-sm font-bold">{candidate.title}</h3>
                  <span className="shrink-0 rounded-full bg-white/10 px-2 py-0.5 text-[10px] font-semibold">
                    {candidate.status}
                  </span>
                </div>
                {candidate.locationLabel && (
                  <p className="truncate text-[11px] text-[var(--sm-hint)]">{candidate.locationLabel}</p>
                )}
                <p className="mt-1 inline-flex rounded-full bg-amber-500/15 px-2 py-0.5 text-[10px] font-semibold text-amber-300">
                  {formatReason(candidate)}
                </p>
              </div>
            </article>
          ))}
        </div>

        <button
          type="button"
          onClick={onClose}
          className="w-full rounded-xl bg-white/10 py-2.5 text-xs font-semibold hover:bg-white/20"
        >
          Закрыть
        </button>
      </div>

      {inspecting && (
        <SpotDetailModal spot={inspecting} onClose={() => setInspecting(null)} />
      )}
    </div>
  );
}
