import { describe, expect, it } from 'vitest';
import { buildInviteLink, extractJoinCode } from '../inviteLink';

describe('inviteLink', () => {
  it('extracts normalized join code from Telegram start_param or URL search', () => {
    expect(extractJoinCode('join_ab12cd34', '')).toBe('AB12CD34');
    expect(extractJoinCode(null, '?join=xy99zz11')).toBe('XY99ZZ11');
    expect(extractJoinCode('join_ab', '?join=good1234')).toBe('GOOD1234');
    expect(extractJoinCode('other_param', '?foo=bar')).toBeNull();
    expect(extractJoinCode('join_../evil', null)).toBeNull();
  });

  it('builds Telegram deep link when bot username is set and web link otherwise', () => {
    expect(buildInviteLink('ab12cd34', '@SpotMatcherBot')).toBe(
      'https://t.me/SpotMatcherBot?startapp=join_AB12CD34',
    );
    expect(buildInviteLink('ab12cd34', null, 'https://spotmatch.example.com/')).toBe(
      'https://spotmatch.example.com/?join=AB12CD34',
    );
  });
});
