import { beforeEach, describe, expect, it, vi } from 'vitest';
import {
  authorizedFetch,
  clearAccessToken,
  getAccessToken,
  setAccessToken,
} from '../api/client';

describe('authorizedFetch', () => {
  beforeEach(() => {
    clearAccessToken();
    vi.restoreAllMocks();
    delete window.Telegram;
  });

  it('silently re-authenticates via TMA initData on 401 and replays request', async () => {
    setAccessToken('expired-jwt');
    window.Telegram = {
      WebApp: {
        initData: 'query_id=1&user=%7B%22id%22%3A1%7D&auth_date=1700000000&hash=abc',
        ready: vi.fn(),
        expand: vi.fn(),
      },
    };

    const observedAuthHeaders: Array<string | null> = [];
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (input instanceof Request) {
        observedAuthHeaders.push(input.headers.get('Authorization'));
        if (input.url.endsWith('/api/boards') && observedAuthHeaders.length === 1) {
          return new Response(null, { status: 401 });
        }
        return new Response(JSON.stringify([{ id: 'b1' }]), { status: 200 });
      }

      expect(String(input)).toContain('/api/auth/telegram-webapp');
      expect(init?.method).toBe('POST');
      return new Response(
        JSON.stringify({
          accessToken: 'fresh-jwt',
          expiresAt: '2026-12-16T12:00:00Z',
          user: { telegramId: 1, firstName: 'Alex' },
        }),
        { status: 200 },
      );
    });

    vi.stubGlobal('fetch', fetchMock);

    const req = new Request('http://localhost/api/boards', { method: 'GET' });
    const response = await authorizedFetch(req);

    expect(response.status).toBe(200);
    expect(observedAuthHeaders).toEqual(['Bearer expired-jwt', 'Bearer fresh-jwt']);
    expect(getAccessToken()).toBe('fresh-jwt');
  });
});
