export interface TelegramWebAppUser {
  id: number;
  first_name: string;
  last_name?: string;
  username?: string;
  language_code?: string;
  photo_url?: string;
}

export interface TelegramThemeParams {
  bg_color?: string;
  text_color?: string;
  hint_color?: string;
  link_color?: string;
  button_color?: string;
  button_text_color?: string;
  secondary_bg_color?: string;
}

export interface TelegramHapticFeedback {
  impactOccurred: (style: 'light' | 'medium' | 'heavy' | 'rigid' | 'soft') => void;
  notificationOccurred: (type: 'error' | 'success' | 'warning') => void;
  selectionChanged: () => void;
}

export interface TelegramWebApp {
  initData: string;
  initDataUnsafe?: {
    user?: TelegramWebAppUser;
    start_param?: string;
  };
  colorScheme?: 'light' | 'dark';
  themeParams?: TelegramThemeParams;
  viewportStableHeight?: number;
  isExpanded?: boolean;
  ready: () => void;
  expand: () => void;
  enableClosingConfirmation?: () => void;
  openLink?: (url: string) => void;
  openTelegramLink?: (url: string) => void;
  HapticFeedback?: TelegramHapticFeedback;
}

export interface TelegramLoginWidgetUser {
  id: number;
  first_name: string;
  last_name?: string;
  username?: string;
  photo_url?: string;
  auth_date: number;
  hash: string;
}

declare global {
  interface Window {
    Telegram?: {
      WebApp?: TelegramWebApp;
    };
    onTelegramAuth?: (user: TelegramLoginWidgetUser) => void;
  }
}

export function getTelegramWebApp(): TelegramWebApp | undefined {
  if (typeof window === 'undefined') {
    return undefined;
  }

  return window.Telegram?.WebApp;
}

export function isTelegramMiniApp(): boolean {
  const tg = getTelegramWebApp();
  return Boolean(tg && typeof tg.initData === 'string' && tg.initData.length > 0);
}

export function initTelegramWebApp(): TelegramWebApp | undefined {
  const tg = getTelegramWebApp();
  if (!tg) {
    return undefined;
  }

  tg.ready();
  tg.expand();
  tg.enableClosingConfirmation?.();

  if (typeof document !== 'undefined' && tg.viewportStableHeight) {
    document.documentElement.style.setProperty(
      '--tg-viewport-stable-height',
      `${tg.viewportStableHeight}px`,
    );
  }

  return tg;
}

export function triggerHaptic(kind: 'light' | 'medium' | 'heavy' | 'success' | 'error'): void {
  const haptic = getTelegramWebApp()?.HapticFeedback;
  if (!haptic) {
    return;
  }

  if (kind === 'success' || kind === 'error') {
    haptic.notificationOccurred(kind);
    return;
  }

  haptic.impactOccurred(kind);
}

export function buildGoogleMapsUrl(
  title: string,
  latitude?: number | null,
  longitude?: number | null,
  searchName?: string | null,
): string {
  if (typeof latitude === 'number' && typeof longitude === 'number') {
    return `https://www.google.com/maps/search/?api=1&query=${latitude},${longitude}`;
  }

  const query = searchName && searchName.trim().length > 0 ? searchName.trim() : title.trim();
  return `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(query)}`;
}

export function openExternalLink(url: string): void {
  const tg = getTelegramWebApp();
  if (tg?.openLink) {
    tg.openLink(url);
    return;
  }

  window.open(url, '_blank', 'noopener,noreferrer');
}

export function shareMatch(title: string, mapUrl: string): void {
  const shareUrl = `https://t.me/share/url?url=${encodeURIComponent(mapUrl)}&text=${encodeURIComponent(`It's a Match in SpotMatch: ${title}`)}`;
  const tg = getTelegramWebApp();

  if (tg?.openTelegramLink) {
    tg.openTelegramLink(shareUrl);
    return;
  }

  if (typeof navigator !== 'undefined' && typeof navigator.share === 'function') {
    void navigator.share({ title: `SpotMatch: ${title}`, url: mapUrl });
    return;
  }

  window.open(shareUrl, '_blank', 'noopener,noreferrer');
}
