import type { MatchDto } from '../api/client';
import { buildGoogleMapsUrl } from './telegram';

export function formatMatchesForClipboard(boardName: string, matches: MatchDto[]): string {
  const header = `SpotMatch — ${boardName} (мэтчей: ${matches.length})`;
  const lines = matches.map((match, index) => {
    const parts: string[] = [`${index + 1}. ${match.spotTitle}`];

    if (match.locationLabel) {
      parts.push(match.locationLabel);
    }

    if (match.priceTier && match.priceTier >= 1 && match.priceTier <= 4) {
      parts.push('$'.repeat(match.priceTier));
    }

    const row: string[] = [parts.join(' · ')];

    if (match.tags && match.tags.length > 0) {
      row.push(`   Теги: ${match.tags.map((tag) => `#${tag}`).join(' ')}`);
    }

    const mapUrl = buildGoogleMapsUrl(
      match.spotTitle,
      match.latitude,
      match.longitude,
      match.searchName,
    );
    row.push(`   Карта: ${mapUrl}`);

    return row.join('\n');
  });

  return [header, ...lines].join('\n\n');
}
