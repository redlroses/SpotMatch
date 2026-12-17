import type { MatchCreatedPush } from '../api/client';
import { buildGoogleMapsUrl, openExternalLink, shareMatch } from '../lib/telegram';

interface MatchCelebrationModalProps {
  match: MatchCreatedPush;
  onClose: () => void;
}

export function MatchCelebrationModal({ match, onClose }: MatchCelebrationModalProps) {
  const mapUrl = buildGoogleMapsUrl(
    match.spotTitle,
    match.latitude,
    match.longitude,
    match.searchName,
  );

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="match-celebration-title"
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 p-4"
    >
      <div className="w-full max-w-sm overflow-hidden rounded-3xl border border-emerald-400/40 bg-[var(--sm-surface)] shadow-2xl">
        {match.photoUrls[0] && (
          <img
            src={match.photoUrls[0]}
            alt={match.spotTitle}
            className="h-44 w-full object-cover"
          />
        )}
        <div className="space-y-3 p-6 text-center">
          <div className="text-3xl">🎉</div>
          <h2 id="match-celebration-title" className="text-2xl font-black text-emerald-300">
            It&apos;s a Match!
          </h2>
          <p className="text-base font-bold">{match.spotTitle}</p>
          <p className="text-xs text-[var(--sm-hint)]">
            Совпало голосов «Да»: {match.matchedVotesCount}
          </p>

          <div className="flex gap-2 pt-2">
            <button
              type="button"
              onClick={() => openExternalLink(mapUrl)}
              className="flex-1 rounded-xl bg-white/10 py-2.5 text-xs font-semibold hover:bg-white/20"
            >
              На карте
            </button>
            <button
              type="button"
              onClick={() => shareMatch(match.spotTitle, mapUrl)}
              className="flex-1 rounded-xl bg-indigo-500/25 py-2.5 text-xs font-semibold text-indigo-200 hover:bg-indigo-500/35"
            >
              Поделиться
            </button>
          </div>

          <button
            type="button"
            onClick={onClose}
            className="w-full rounded-xl bg-[var(--sm-accent)] py-3 text-sm font-semibold text-[var(--sm-accent-text)]"
          >
            Продолжить
          </button>
        </div>
      </div>
    </div>
  );
}
