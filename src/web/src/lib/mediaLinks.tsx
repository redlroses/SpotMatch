import type { FC } from 'react';

export type MediaLinkType = 'instagram' | 'tiktok' | 'youtube' | 'maps' | 'other';

export interface MediaLinkInfo {
  type: MediaLinkType;
  label: string;
  actionText: string;
}

export function getMediaLinkInfo(url?: string | null): MediaLinkInfo {
  if (!url) {
    return { type: 'other', label: 'Ссылка', actionText: 'Открыть источник' };
  }

  const lower = url.toLowerCase();
  if (lower.includes('instagram.com') || lower.includes('instagr.am')) {
    return { type: 'instagram', label: 'Reel', actionText: 'Смотреть Reel' };
  }

  if (lower.includes('tiktok.com')) {
    return { type: 'tiktok', label: 'TikTok', actionText: 'Смотреть TikTok' };
  }

  if (lower.includes('youtube.com') || lower.includes('youtu.be')) {
    return { type: 'youtube', label: 'Video', actionText: 'Смотреть видео' };
  }

  if (
    lower.includes('google.com/maps') ||
    lower.includes('maps.app.goo.gl') ||
    lower.includes('yandex.ru/maps') ||
    lower.includes('yandex.com/maps') ||
    lower.includes('2gis.')
  ) {
    return { type: 'maps', label: 'Карта', actionText: 'Открыть на карте' };
  }

  return { type: 'other', label: 'Ссылка', actionText: 'Открыть источник' };
}

export const MediaLinkIcon: FC<{ type: MediaLinkType; size?: number }> = ({
  type,
  size = 16,
}) => {
  if (type === 'instagram') {
    return (
      <svg
        width={size}
        height={size}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        aria-hidden="true"
      >
        <rect x="2" y="2" width="20" height="20" rx="5" ry="5" />
        <path d="M16 11.37A4 4 0 1 1 12.63 8 4 4 0 0 1 16 11.37z" />
        <line x1="17.5" y1="6.5" x2="17.51" y2="6.5" />
      </svg>
    );
  }

  if (type === 'tiktok') {
    return (
      <svg
        width={size}
        height={size}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        aria-hidden="true"
      >
        <path d="M9 12a4 4 0 1 0 4 4V4a5 5 0 0 0 5 5" />
      </svg>
    );
  }

  if (type === 'youtube') {
    return (
      <svg
        width={size}
        height={size}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        aria-hidden="true"
      >
        <rect x="2" y="5" width="20" height="14" rx="4" />
        <polygon points="10 9 15 12 10 15 10 9" fill="currentColor" stroke="none" />
      </svg>
    );
  }

  if (type === 'maps') {
    return (
      <svg
        width={size}
        height={size}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        aria-hidden="true"
      >
        <path d="M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0z" />
        <circle cx="12" cy="10" r="3" />
      </svg>
    );
  }

  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71" />
      <path d="M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71" />
    </svg>
  );
};
