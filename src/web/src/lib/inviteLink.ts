import { getTelegramWebApp } from './telegram';

const JOIN_CODE_PATTERN = /^[A-Za-z0-9]{4,16}$/;

export function extractJoinCode(startParam?: string | null, search?: string | null): string | null {
  if (startParam && startParam.toLowerCase().startsWith('join_')) {
    const candidate = startParam.slice('join_'.length).trim();
    if (JOIN_CODE_PATTERN.test(candidate)) {
      return candidate.toUpperCase();
    }
  }

  if (search) {
    const params = new URLSearchParams(search);
    const rawJoin = params.get('join')?.trim();
    if (rawJoin && JOIN_CODE_PATTERN.test(rawJoin)) {
      return rawJoin.toUpperCase();
    }
  }

  return null;
}

export function buildInviteLink(
  inviteCode: string,
  botUsername?: string | null,
  origin?: string,
): string {
  const normalizedCode = inviteCode.trim().toUpperCase();
  const cleanBot = botUsername?.trim().replace(/^@/, '');

  if (cleanBot) {
    return `https://t.me/${cleanBot}?startapp=join_${normalizedCode}`;
  }

  const baseOrigin = (
    origin ?? (typeof window !== 'undefined' ? window.location.origin : 'http://localhost')
  ).replace(/\/$/, '');

  return `${baseOrigin}/?join=${encodeURIComponent(normalizedCode)}`;
}

export async function shareInviteLink(
  boardName: string,
  inviteCode: string,
  botUsername?: string | null,
): Promise<'shared' | 'copied'> {
  const url = buildInviteLink(inviteCode, botUsername);
  const text = `Присоединяйся к доске «${boardName}» в SpotMatch!`;
  const tg = getTelegramWebApp();

  if (tg?.openTelegramLink) {
    tg.openTelegramLink(
      `https://t.me/share/url?url=${encodeURIComponent(url)}&text=${encodeURIComponent(text)}`,
    );
    return 'shared';
  }

  if (typeof navigator !== 'undefined' && typeof navigator.share === 'function') {
    try {
      await navigator.share({ title: `SpotMatch: ${boardName}`, text, url });
      return 'shared';
    } catch {
      if (typeof navigator.clipboard !== 'undefined') {
        await navigator.clipboard.writeText(url);
        return 'copied';
      }
    }
  }

  if (typeof navigator !== 'undefined' && navigator.clipboard) {
    await navigator.clipboard.writeText(url);
  }

  return 'copied';
}
