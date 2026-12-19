import createClient from 'openapi-fetch';
import type { components, paths } from './schema';
import { getTelegramWebApp } from '../lib/telegram';

export type AuthResponse = components['schemas']['AuthResponse'];
export type UserProfileDto = components['schemas']['UserProfileDto'];
export type BoardSummaryDto = components['schemas']['BoardSummaryDto'];
export type BoardDetailDto = components['schemas']['BoardDetailDto'];
export type BoardMemberDto = components['schemas']['BoardMemberDto'];
export type BoardIconUploadDto = components['schemas']['BoardIconUploadDto'];
export type BoardRole = components['schemas']['BoardRole'];
export type MatchRule = components['schemas']['MatchRule'];
export type CreateBoardRequest = components['schemas']['CreateBoardRequest'];
export type UpdateBoardRequest = components['schemas']['UpdateBoardRequest'];
export type SpotDto = components['schemas']['SpotDto'];
export type SpotStatus = components['schemas']['SpotStatus'];
export type PagedSpotsDto = components['schemas']['PagedSpotsDto'];
export type CreateSpotRequest = components['schemas']['CreateSpotRequest'];
export type UpdateSpotRequest = components['schemas']['UpdateSpotRequest'];
export type ModerateSpotRequest = components['schemas']['ModerateSpotRequest'];
export type ImportPhotoFromUrlRequest = components['schemas']['ImportPhotoFromUrlRequest'];
export type GenerateSpotDraftRequest = components['schemas']['GenerateSpotDraftRequest'];
export type SpotAiDraftDto = components['schemas']['SpotAiDraftDto'];
export type CheckDuplicatesRequest = components['schemas']['CheckDuplicatesRequest'];
export type DuplicateCandidateDto = components['schemas']['DuplicateCandidateDto'];
export type BoardSpotFacetsDto = components['schemas']['BoardSpotFacetsDto'];
export type PhotoUploadDto = components['schemas']['PhotoUploadDto'];
export type MatchDto = components['schemas']['MatchDto'];
export type VoterDto = components['schemas']['VoterDto'];
export type ConsensusSpotDto = components['schemas']['ConsensusSpotDto'];
export type MyVotedSpotDto = components['schemas']['MyVotedSpotDto'];
export type VoteResultDto = components['schemas']['VoteResultDto'];
export type VoteValue = components['schemas']['VoteValue'];
export type ProblemDetails = components['schemas']['ProblemDetails'];

export interface MatchCreatedPush {
  boardId: string;
  spotId: string;
  spotTitle: string;
  matchedVotesCount: number;
  matchedAt: string;
  latitude: number | null;
  longitude: number | null;
  searchName: string | null;
  photoUrls: string[];
  thumbUrls: string[];
}

export interface MatchRevokedPush {
  boardId: string;
  spotId: string;
}

export interface SpotUpdatedPush {
  boardId: string;
  spotId: string;
  status: string;
  reason: string;
}

const TOKEN_STORAGE_KEY = 'spotmatch_access_token';

let memoryToken: string | null = null;
let refreshPromise: Promise<string | null> | null = null;
let unauthorizedHandler: (() => void) | null = null;

export function getAccessToken(): string | null {
  if (memoryToken) {
    return memoryToken;
  }

  try {
    const stored = typeof sessionStorage !== 'undefined' ? sessionStorage.getItem(TOKEN_STORAGE_KEY) : null;
    if (stored) {
      memoryToken = stored;
      return stored;
    }
  } catch {
    return memoryToken;
  }

  return null;
}

export function setAccessToken(token: string): void {
  memoryToken = token;
  try {
    if (typeof sessionStorage !== 'undefined') {
      sessionStorage.setItem(TOKEN_STORAGE_KEY, token);
    }
  } catch {
    return;
  }
}

export function clearAccessToken(): void {
  memoryToken = null;
  try {
    if (typeof sessionStorage !== 'undefined') {
      sessionStorage.removeItem(TOKEN_STORAGE_KEY);
    }
  } catch {
    return;
  }
}

export function setUnauthorizedHandler(handler: (() => void) | null): void {
  unauthorizedHandler = handler;
}

async function silentTmaReauth(): Promise<string | null> {
  const initData = getTelegramWebApp()?.initData;
  if (!initData) {
    return null;
  }

  if (refreshPromise) {
    return refreshPromise;
  }

  refreshPromise = (async () => {
    try {
      const response = await globalThis.fetch(`${resolveBaseUrl()}/api/auth/telegram-webapp`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ initData }),
      });

      if (!response.ok) {
        return null;
      }

      const payload = (await response.json()) as AuthResponse;
      setAccessToken(payload.accessToken);
      return payload.accessToken;
    } catch {
      return null;
    } finally {
      refreshPromise = null;
    }
  })();

  return refreshPromise;
}

function withBearer(request: Request, token: string | null): Request {
  const headers = new Headers(request.headers);
  if (token && !request.url.includes('/api/auth/')) {
    headers.set('Authorization', `Bearer ${token}`);
  }
  return new Request(request, { headers });
}

export async function authorizedFetch(input: Request): Promise<Response> {
  const replaySeed = input.clone();
  const initialRequest = withBearer(input, getAccessToken());
  const response = await globalThis.fetch(initialRequest);

  if (response.status !== 401 || input.url.includes('/api/auth/')) {
    return response;
  }

  const nextToken = await silentTmaReauth();
  if (!nextToken) {
    clearAccessToken();
    unauthorizedHandler?.();
    return response;
  }

  return globalThis.fetch(withBearer(replaySeed, nextToken));
}

function resolveBaseUrl(): string {
  if (typeof window !== 'undefined' && window.location?.origin && window.location.origin !== 'null') {
    return window.location.origin;
  }

  return 'http://localhost';
}

export const apiClient = createClient<paths>({
  baseUrl: resolveBaseUrl(),
  fetch: authorizedFetch,
});

export async function uploadSpotPhoto(
  boardId: string,
  spotId: string,
  file: File,
): Promise<PhotoUploadDto> {
  const form = new FormData();
  form.append('file', file);

  const request = new Request(`${resolveBaseUrl()}/api/boards/${boardId}/spots/${spotId}/photos`, {
    method: 'POST',
    body: form,
  });

  const response = await authorizedFetch(request);
  if (!response.ok) {
    let message = 'Не удалось загрузить фото.';
    try {
      const problem = (await response.json()) as ProblemDetails;
      message = problem.detail || problem.title || message;
    } catch {
      message = `${message} (${response.status})`;
    }
    throw new Error(message);
  }

  return (await response.json()) as PhotoUploadDto;
}

export async function uploadBoardIcon(
  boardId: string,
  file: File,
): Promise<BoardIconUploadDto> {
  const form = new FormData();
  form.append('file', file);

  const request = new Request(`${resolveBaseUrl()}/api/boards/${boardId}/icon`, {
    method: 'POST',
    body: form,
  });

  const response = await authorizedFetch(request);
  if (!response.ok) {
    let message = 'Не удалось загрузить иконку доски.';
    try {
      const problem = (await response.json()) as ProblemDetails;
      message = problem.detail || problem.title || message;
    } catch {
      message = `${message} (${response.status})`;
    }
    throw new Error(message);
  }

  return (await response.json()) as BoardIconUploadDto;
}

export function extractApiError(error: unknown, fallback: string): string {
  if (error && typeof error === 'object') {
    const record = error as Partial<ProblemDetails> & { message?: string };
    if (typeof record.detail === 'string' && record.detail.length > 0) {
      return record.detail;
    }
    if (typeof record.title === 'string' && record.title.length > 0) {
      return record.title;
    }
    if (typeof record.message === 'string' && record.message.length > 0) {
      return record.message;
    }
  }

  return fallback;
}
