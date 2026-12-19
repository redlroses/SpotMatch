import {
  forwardRef,
  useCallback,
  useEffect,
  useImperativeHandle,
  useRef,
  useState,
  type MouseEvent,
} from 'react';
import type { SpotDto, VoteValue } from '../api/client';
import { getMediaLinkInfo, MediaLinkIcon } from '../lib/mediaLinks';
import { buildGoogleMapsUrl, openExternalLink, triggerHaptic } from '../lib/telegram';

export interface SwipeCardHandle {
  swipe: (vote: VoteValue) => void;
}

interface SwipeCardProps {
  spot: SpotDto;
  boardCategory: string;
  isTop: boolean;
  isActive: boolean;
  onVote: (spot: SpotDto, vote: VoteValue) => void;
}

export const SwipeCard = forwardRef<SwipeCardHandle, SwipeCardProps>(
  ({ spot, boardCategory, isTop, isActive, onVote }, ref) => {
    const [photoIndex, setPhotoIndex] = useState(0);
    const [expanded, setExpanded] = useState(false);
    const [voteOverlay, setVoteOverlay] = useState<VoteValue | null>(null);
    const [isExiting, setIsExiting] = useState(false);

    const cardRef = useRef<HTMLElement | null>(null);
    const startXRef = useRef(0);
    const startYRef = useRef(0);
    const draggingRef = useRef(false);
    const exitTimerRef = useRef<number | null>(null);

    useEffect(() => {
      setPhotoIndex(0);
      setExpanded(false);
      setVoteOverlay(null);
      setIsExiting(false);
      if (cardRef.current) {
        cardRef.current.style.transition = '';
        cardRef.current.style.transform = '';
        cardRef.current.style.opacity = '';
      }
    }, [spot.id]);

    useEffect(
      () => () => {
        if (exitTimerRef.current !== null) {
          window.clearTimeout(exitTimerRef.current);
        }
      },
      [],
    );

    const triggerVote = useCallback(
      (vote: VoteValue) => {
        if (!isTop || !isActive || isExiting) {
          return;
        }

        setIsExiting(true);
        setVoteOverlay(vote);
        triggerHaptic(vote === 'Yes' ? 'medium' : 'light');

        if (cardRef.current) {
          const targetTransform =
            vote === 'Yes'
              ? 'translate(120%, -18px) rotate(16deg)'
              : vote === 'No'
                ? 'translate(-120%, -18px) rotate(-16deg)'
                : 'translate(0, -110%) scale(0.92)';
          cardRef.current.style.transition = 'transform 240ms ease-in, opacity 240ms ease-in';
          cardRef.current.style.transform = targetTransform;
          cardRef.current.style.opacity = '0';
        }

        exitTimerRef.current = window.setTimeout(() => {
          onVote(spot, vote);
        }, 230);
      },
      [isActive, isExiting, isTop, onVote, spot],
    );

    useImperativeHandle(ref, () => ({ swipe: triggerVote }), [triggerVote]);

    const snapBack = useCallback(() => {
      const el = cardRef.current;
      if (!el) {
        return;
      }

      el.style.transition = 'transform 280ms cubic-bezier(0.34, 1.56, 0.64, 1)';
      el.style.transform = '';
      setVoteOverlay(null);
      window.setTimeout(() => {
        if (cardRef.current) {
          cardRef.current.style.transition = '';
        }
      }, 280);
    }, []);

    const isInteractiveTarget = (target: EventTarget | null): boolean =>
      target instanceof HTMLElement && Boolean(target.closest('button, a, [data-no-drag]'));

    const updateDragVisual = useCallback((dx: number, dy: number) => {
      const el = cardRef.current;
      if (!el) {
        return;
      }

      el.style.transition = 'none';
      el.style.transform = `translate(${dx}px, ${dy}px) rotate(${dx * 0.045}deg)`;

      if (Math.abs(dy) > Math.abs(dx) && dy < -50) {
        setVoteOverlay('Maybe');
      } else if (dx > 40) {
        setVoteOverlay('Yes');
      } else if (dx < -40) {
        setVoteOverlay('No');
      } else {
        setVoteOverlay(null);
      }
    }, []);

    const finalizeDrag = useCallback(
      (dx: number, dy: number) => {
        if (Math.abs(dy) > Math.abs(dx) && dy < -95) {
          triggerVote('Maybe');
          return;
        }

        if (dx > 85) {
          triggerVote('Yes');
          return;
        }

        if (dx < -85) {
          triggerVote('No');
          return;
        }

        snapBack();
      },
      [snapBack, triggerVote],
    );

    useEffect(() => {
      const el = cardRef.current;
      if (!el || !isTop) {
        return;
      }

      const onTouchStart = (e: TouchEvent) => {
        if (!isActive || isExiting || isInteractiveTarget(e.target)) {
          return;
        }
        draggingRef.current = true;
        startXRef.current = e.touches[0].clientX;
        startYRef.current = e.touches[0].clientY;
      };

      const onTouchMove = (e: TouchEvent) => {
        if (!draggingRef.current) {
          return;
        }
        const dx = e.touches[0].clientX - startXRef.current;
        const dy = e.touches[0].clientY - startYRef.current;
        if (Math.abs(dx) > 10 || dy < -10) {
          e.preventDefault();
        }
        updateDragVisual(dx, dy);
      };

      const onTouchEnd = (e: TouchEvent) => {
        if (!draggingRef.current) {
          return;
        }
        draggingRef.current = false;
        const dx = e.changedTouches[0].clientX - startXRef.current;
        const dy = e.changedTouches[0].clientY - startYRef.current;
        finalizeDrag(dx, dy);
      };

      const onTouchCancel = () => {
        if (!draggingRef.current) {
          return;
        }
        draggingRef.current = false;
        snapBack();
      };

      el.addEventListener('touchstart', onTouchStart, { passive: true });
      el.addEventListener('touchmove', onTouchMove, { passive: false });
      el.addEventListener('touchend', onTouchEnd, { passive: true });
      el.addEventListener('touchcancel', onTouchCancel, { passive: true });

      return () => {
        el.removeEventListener('touchstart', onTouchStart);
        el.removeEventListener('touchmove', onTouchMove);
        el.removeEventListener('touchend', onTouchEnd);
        el.removeEventListener('touchcancel', onTouchCancel);
      };
    }, [finalizeDrag, isActive, isExiting, isTop, snapBack, updateDragVisual]);

    function handleMouseDown(e: MouseEvent<HTMLElement>) {
      if (!isTop || !isActive || isExiting || isInteractiveTarget(e.target)) {
        return;
      }
      draggingRef.current = true;
      startXRef.current = e.clientX;
      startYRef.current = e.clientY;
    }

    function handleMouseMove(e: MouseEvent<HTMLElement>) {
      if (!draggingRef.current) {
        return;
      }
      updateDragVisual(e.clientX - startXRef.current, e.clientY - startYRef.current);
    }

    function handleMouseUp(e: MouseEvent<HTMLElement>) {
      if (!draggingRef.current) {
        return;
      }
      draggingRef.current = false;
      finalizeDrag(e.clientX - startXRef.current, e.clientY - startYRef.current);
    }

    const photos = spot.photoUrls;
    const activePhoto = photos[photoIndex] ?? null;
    const mediaInfo = spot.sourceUrl ? getMediaLinkInfo(spot.sourceUrl) : null;
    const hasCoords = typeof spot.latitude === 'number' && typeof spot.longitude === 'number';
    const hasMeta = Boolean(spot.sourceUrl || hasCoords || spot.searchName);
    const hasDetails = Boolean(spot.detailedDescription || hasMeta);
    const mapUrl = buildGoogleMapsUrl(spot.title, spot.latitude, spot.longitude, spot.searchName);

    return (
      <article
        ref={cardRef}
        onMouseDown={handleMouseDown}
        onMouseMove={handleMouseMove}
        onMouseUp={handleMouseUp}
        onMouseLeave={(e) => {
          if (draggingRef.current) {
            handleMouseUp(e);
          }
        }}
        data-testid="swipe-card"
        className="relative flex w-full flex-col overflow-hidden rounded-3xl border border-white/10 bg-[var(--sm-surface)] shadow-xl select-none"
      >
        <div className="relative aspect-[4/3] w-full overflow-hidden bg-gradient-to-br from-indigo-900/70 via-zinc-900 to-fuchsia-900/60">
          {activePhoto ? (
            <img
              src={activePhoto}
              alt={spot.title}
              className="h-full w-full object-cover"
              draggable={false}
            />
          ) : (
            <div className="flex h-full w-full flex-col items-center justify-center p-6 text-center">
              <span className="rounded-full bg-white/10 px-3 py-1 text-xs font-semibold">
                {spot.category || boardCategory}
              </span>
              <span className="mt-2 text-lg font-bold text-white/90">{spot.title}</span>
            </div>
          )}

          {voteOverlay === 'Yes' && (
            <div className="pointer-events-none absolute left-4 top-4 -rotate-6 rounded-xl border-2 border-emerald-400 bg-emerald-500/25 px-3 py-1 text-sm font-black tracking-wide text-emerald-200 backdrop-blur-sm">
              ✓ ДА
            </div>
          )}
          {voteOverlay === 'No' && (
            <div className="pointer-events-none absolute right-4 top-4 rotate-6 rounded-xl border-2 border-rose-400 bg-rose-500/25 px-3 py-1 text-sm font-black tracking-wide text-rose-200 backdrop-blur-sm">
              ✕ НЕТ
            </div>
          )}
          {voteOverlay === 'Maybe' && (
            <div className="pointer-events-none absolute left-1/2 top-4 -translate-x-1/2 rounded-xl border-2 border-amber-400 bg-amber-500/25 px-3 py-1 text-sm font-black tracking-wide text-amber-200 backdrop-blur-sm">
              ? МОЖЕТ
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
                data-no-drag
                aria-label="Предыдущее фото"
                onClick={(e) => {
                  e.stopPropagation();
                  setPhotoIndex((i) => (i > 0 ? i - 1 : photos.length - 1));
                }}
                className="absolute inset-y-0 left-0 w-1/3 cursor-pointer"
              />
              <button
                type="button"
                data-no-drag
                aria-label="Следующее фото"
                onClick={(e) => {
                  e.stopPropagation();
                  setPhotoIndex((i) => (i + 1) % photos.length);
                }}
                className="absolute inset-y-0 right-0 w-1/3 cursor-pointer"
              />
            </>
          )}
        </div>

        <div className="space-y-3 p-5">
          <div className="flex items-start justify-between gap-2">
            <div className="min-w-0 flex-1">
              <h2 className="text-xl font-extrabold leading-tight">{spot.title}</h2>
              {spot.locationLabel && (
                <p className="mt-0.5 text-xs text-[var(--sm-hint)]">📍 {spot.locationLabel}</p>
              )}
            </div>
            <div className="flex shrink-0 items-center gap-1.5">
              {spot.priceTier && (
                <span className="rounded-lg bg-white/10 px-2 py-1 text-xs font-semibold text-emerald-300">
                  {'$'.repeat(spot.priceTier)}
                </span>
              )}
              {spot.sourceUrl && mediaInfo && (
                <button
                  type="button"
                  data-no-drag
                  aria-label={mediaInfo.actionText}
                  onClick={(e) => {
                    e.stopPropagation();
                    openExternalLink(spot.sourceUrl!);
                  }}
                  className="inline-flex items-center gap-1 rounded-lg border border-white/10 bg-white/10 px-2 py-1 text-[11px] font-semibold text-[var(--sm-text)] transition hover:bg-white/20"
                >
                  <MediaLinkIcon type={mediaInfo.type} size={13} />
                  <span>{mediaInfo.label}</span>
                </button>
              )}
            </div>
          </div>

          <p className="text-sm text-[var(--sm-text)]/90">{spot.briefDescription}</p>

          {spot.tags.length > 0 && (
            <div className="flex flex-wrap gap-1.5">
              {spot.tags.map((tag) => (
                <span
                  key={tag}
                  className="rounded-full bg-white/10 px-2.5 py-0.5 text-[11px] text-[var(--sm-hint)]"
                >
                  #{tag}
                </span>
              ))}
            </div>
          )}

          {hasDetails && (
            <div>
              <button
                type="button"
                data-no-drag
                onClick={(e) => {
                  e.stopPropagation();
                  setExpanded((prev) => !prev);
                }}
                className="text-xs font-semibold text-[var(--sm-link)]"
              >
                {expanded ? '▲ Свернуть' : '▼ Подробнее'}
              </button>

              {expanded && (
                <div
                  data-no-drag
                  className="mt-2 max-h-48 space-y-2 overflow-y-auto rounded-2xl border border-white/10 bg-black/25 p-3"
                >
                  {spot.detailedDescription && (
                    <p className="whitespace-pre-line text-xs leading-relaxed text-[var(--sm-hint)]">
                      {spot.detailedDescription}
                    </p>
                  )}

                  {hasMeta && (
                    <div className="flex flex-col gap-1.5 pt-1">
                      {spot.sourceUrl && mediaInfo && (
                        <button
                          type="button"
                          onClick={() => openExternalLink(spot.sourceUrl!)}
                          className="flex items-center justify-between rounded-xl bg-white/5 px-3 py-2 text-left text-xs font-medium text-[var(--sm-text)] hover:bg-white/10"
                        >
                          <span className="flex items-center gap-2">
                            <MediaLinkIcon type={mediaInfo.type} size={14} />
                            <span>{mediaInfo.actionText}</span>
                          </span>
                          <span aria-hidden="true">↗</span>
                        </button>
                      )}
                      {(hasCoords || spot.searchName) && (
                        <button
                          type="button"
                          onClick={() => openExternalLink(mapUrl)}
                          className="flex items-center justify-between rounded-xl bg-white/5 px-3 py-2 text-left text-xs font-medium text-[var(--sm-text)] hover:bg-white/10"
                        >
                          <span className="truncate">
                            📍 {hasCoords ? `${spot.latitude!.toFixed(4)}, ${spot.longitude!.toFixed(4)}` : 'Открыть на карте'}
                          </span>
                          <span aria-hidden="true">↗</span>
                        </button>
                      )}
                      {spot.searchName && (
                        <button
                          type="button"
                          onClick={() =>
                            openExternalLink(
                              `https://www.google.com/search?q=${encodeURIComponent(spot.searchName!)}`,
                            )
                          }
                          className="flex items-center justify-between rounded-xl bg-white/5 px-3 py-2 text-left text-xs font-medium text-[var(--sm-text)] hover:bg-white/10"
                        >
                          <span className="truncate">🔍 {spot.searchName}</span>
                          <span aria-hidden="true">↗</span>
                        </button>
                      )}
                    </div>
                  )}
                </div>
              )}
            </div>
          )}
        </div>
      </article>
    );
  },
);

SwipeCard.displayName = 'SwipeCard';
