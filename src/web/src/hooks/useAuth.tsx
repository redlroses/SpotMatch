import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import {
  apiClient,
  clearAccessToken,
  extractApiError,
  getAccessToken,
  setAccessToken,
  setUnauthorizedHandler,
  type UserProfileDto,
} from '../api/client';
import {
  getTelegramWebApp,
  initTelegramWebApp,
  isTelegramMiniApp,
  type TelegramLoginWidgetUser,
} from '../lib/telegram';

interface AuthContextValue {
  user: UserProfileDto | null;
  isLoading: boolean;
  isTma: boolean;
  error: string | null;
  retryInit: () => void;
  loginWithTelegramWidget: (widgetUser: TelegramLoginWidgetUser) => Promise<void>;
  loginDev: (telegramId: number, firstName: string, username?: string) => Promise<void>;
  logout: () => void;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<UserProfileDto | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [isTma, setIsTma] = useState(false);

  const authenticate = useCallback(async () => {
    setIsLoading(true);
    setError(null);

    try {
      initTelegramWebApp();
      const tmaMode = isTelegramMiniApp();
      setIsTma(tmaMode);

      const existingToken = getAccessToken();
      if (existingToken) {
        const me = await apiClient.GET('/api/users/me');
        if (me.data) {
          setUser(me.data);
          return;
        }
        clearAccessToken();
      }

      if (tmaMode) {
        const initData = getTelegramWebApp()?.initData;
        if (!initData) {
          setError('Не удалось получить initData из Telegram Mini App.');
          return;
        }

        const auth = await apiClient.POST('/api/auth/telegram-webapp', {
          body: { initData },
        });

        if (auth.data) {
          setAccessToken(auth.data.accessToken);
          setUser(auth.data.user);
          return;
        }

        setError(extractApiError(auth.error, 'Ошибка авторизации Telegram Mini App.'));
      }
    } catch (err) {
      setError(extractApiError(err, 'Не удалось связаться с сервером.'));
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    setUnauthorizedHandler(() => {
      setUser(null);
    });

    void authenticate();

    return () => {
      setUnauthorizedHandler(null);
    };
  }, [authenticate]);

  const loginWithTelegramWidget = useCallback(async (widgetUser: TelegramLoginWidgetUser) => {
    setError(null);
    const response = await apiClient.POST('/api/auth/telegram-login', {
      body: {
        id: widgetUser.id,
        firstName: widgetUser.first_name,
        lastName: widgetUser.last_name ?? null,
        username: widgetUser.username ?? null,
        photoUrl: widgetUser.photo_url ?? null,
        authDate: widgetUser.auth_date,
        hash: widgetUser.hash,
      },
    });

    if (response.data) {
      setAccessToken(response.data.accessToken);
      setUser(response.data.user);
      return;
    }

    const message = extractApiError(response.error, 'Не удалось войти через Telegram Login.');
    setError(message);
    throw new Error(message);
  }, []);

  const loginDev = useCallback(async (telegramId: number, firstName: string, username?: string) => {
    setError(null);
    const response = await apiClient.POST('/api/auth/dev', {
      body: {
        telegramId,
        firstName,
        username: username ?? null,
      },
    });

    if (response.data) {
      setAccessToken(response.data.accessToken);
      setUser(response.data.user);
      return;
    }

    const message = extractApiError(response.error, 'Dev-вход недоступен.');
    setError(message);
    throw new Error(message);
  }, []);

  const logout = useCallback(() => {
    clearAccessToken();
    setUser(null);
    setError(null);
  }, []);

  return (
    <AuthContext.Provider
      value={{
        user,
        isLoading,
        isTma,
        error,
        retryInit: () => {
          void authenticate();
        },
        loginWithTelegramWidget,
        loginDev,
        logout,
      }}
    >
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error('useAuth must be used inside AuthProvider.');
  }
  return ctx;
}
