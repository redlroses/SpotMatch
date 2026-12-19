import { describe, expect, it } from 'vitest';
import { formatMatchesForClipboard } from '../matchExport';
import type { MatchDto } from '../../api/client';

describe('matchExport', () => {
  it('formats matches list with price tiers, tags, and Google Maps links', () => {
    const matches: MatchDto[] = [
      {
        boardId: 'b1',
        spotId: 's1',
        spotTitle: 'Kurasu Kyoto',
        photoUrls: [],
        thumbUrls: [],
        matchedVotesCount: 2,
        yesCount: 2,
        maybeCount: 0,
        noCount: 0,
        matchedAt: '2026-12-19T00:00:00Z',
        latitude: 35.0,
        longitude: 135.7,
        searchName: 'Kurasu Kyoto',
        locationLabel: 'Kyoto Station',
        category: 'Cafe',
        priceTier: 2,
        briefDescription: 'Specialty pour-over',
        detailedDescription: null,
        tags: ['coffee', 'specialty'],
        sourceUrl: null,
        voters: [],
      },
    ];

    const output = formatMatchesForClipboard('Kyoto Trip', matches);
    expect(output).toContain('SpotMatch — Kyoto Trip (мэтчей: 1)');
    expect(output).toContain('1. Kurasu Kyoto · Kyoto Station · $$');
    expect(output).toContain('#coffee #specialty');
    expect(output).toContain('https://www.google.com/maps/search/?api=1&query=35,135.7');
  });
});
