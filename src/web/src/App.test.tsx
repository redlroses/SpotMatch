import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { App } from './App';
import { clearAccessToken } from './api/client';
import { AuthProvider } from './hooks/useAuth';

describe('App shell (TMA & Web)', () => {
  beforeEach(() => {
    clearAccessToken();
    vi.restoreAllMocks();
    delete window.Telegram;
  });

  function renderWithProviders() {
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });

    return render(
      <QueryClientProvider client={queryClient}>
        <AuthProvider>
          <App />
        </AuthProvider>
      </QueryClientProvider>,
    );
  }

  it('calls Telegram WebApp ready and expand, signs in, and renders boards in TMA mode', async () => {
    const readyMock = vi.fn();
    const expandMock = vi.fn();

    window.Telegram = {
      WebApp: {
        initData: 'user=%7B%22id%22%3A777%2C%22first_name%22%3A%22TmaUser%22%7D&auth_date=1700000000&hash=xyz',
        viewportStableHeight: 720,
        ready: readyMock,
        expand: expandMock,
      },
    };

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = input instanceof Request ? input.url : String(input);
      if (url.endsWith('/api/auth/telegram-webapp')) {
        return new Response(
          JSON.stringify({
            accessToken: 'tma-jwt-token',
            expiresAt: '2026-12-16T12:00:00Z',
            user: {
              telegramId: 777,
              username: 'tma_user',
              firstName: 'TmaUser',
              lastName: null,
              photoUrl: null,
              languageCode: 'ru',
            },
          }),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        );
      }

      if (url.endsWith('/api/boards')) {
        return new Response(
          JSON.stringify([
            {
              id: 'board-1',
              name: 'Tokyo Food Tour',
              category: 'Food',
              matchRule: 'Majority',
              expiresAt: null,
              isArchived: false,
              role: 'Admin',
              memberCount: 3,
              iconUrl: null,
            },
          ]),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        );
      }

      return new Response('{}', { status: 404 });
    });

    vi.stubGlobal('fetch', fetchMock);

    renderWithProviders();

    expect(readyMock).toHaveBeenCalledTimes(1);
    expect(expandMock).toHaveBeenCalledTimes(1);

    await waitFor(() => expect(screen.getByText('Tokyo Food Tour')).toBeInTheDocument());
  });

  it('renders standalone Web login fallback when Telegram WebApp is absent', async () => {
    renderWithProviders();

    await waitFor(() => expect(screen.getByText('Локальный Dev-вход')).toBeInTheDocument());
    expect(screen.getByRole('button', { name: 'Войти в SpotMatch' })).toBeInTheDocument();
  });
});
