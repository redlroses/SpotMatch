import { describe, expect, it } from 'vitest';
import { getMediaLinkInfo } from '../lib/mediaLinks';

describe('getMediaLinkInfo', () => {
  it('detects Instagram, TikTok, YouTube, map providers, and generic links', () => {
    expect(getMediaLinkInfo('https://www.instagram.com/reel/abc123').type).toBe('instagram');
    expect(getMediaLinkInfo('https://instagr.am/p/xyz').label).toBe('Reel');
    expect(getMediaLinkInfo('https://www.tiktok.com/@user/video/123').type).toBe('tiktok');
    expect(getMediaLinkInfo('https://youtu.be/dQw4w9WgXcQ').type).toBe('youtube');
    expect(getMediaLinkInfo('https://www.google.com/maps/search/?api=1&query=1,2').type).toBe('maps');
    expect(getMediaLinkInfo('https://yandex.ru/maps/213/moscow').type).toBe('maps');
    expect(getMediaLinkInfo('https://2gis.ru/moscow/firm/123').type).toBe('maps');
    expect(getMediaLinkInfo('https://example.com/menu').type).toBe('other');
    expect(getMediaLinkInfo(null).label).toBe('Ссылка');
  });
});
