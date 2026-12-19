import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type BoardDetailDto,
  type BoardSummaryDto,
  type MatchRule,
} from '../api/client';
import { useAuth } from '../hooks/useAuth';

const CATEGORY_PRESETS = ['Food', 'Dates', 'Travel', 'Activities', 'Stays'];

interface BoardsViewProps {
  onSelectBoard: (boardId: string) => void;
}

export function BoardsView({ onSelectBoard }: BoardsViewProps) {
  const { user, logout, isTma } = useAuth();
  const queryClient = useQueryClient();

  const [showCreate, setShowCreate] = useState(false);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [category, setCategory] = useState('Food');
  const [matchRule, setMatchRule] = useState<MatchRule>('Majority');
  const [minMatchCount, setMinMatchCount] = useState('2');
  const [requireApproval, setRequireApproval] = useState(false);

  const [inviteCode, setInviteCode] = useState('');
  const [feedbackError, setFeedbackError] = useState<string | null>(null);

  const boardsQuery = useQuery({
    queryKey: ['boards'],
    queryFn: async () => {
      const response = await apiClient.GET('/api/boards');
      if (!response.data) {
        const err = 'error' in response ? response.error : undefined;
        throw new Error(extractApiError(err, 'Не удалось загрузить доски.'));
      }
      return response.data;
    },
  });

  const createMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.POST('/api/boards', {
        body: {
          name: name.trim(),
          description: description.trim() || null,
          category: category.trim() || 'Food',
          matchRule,
          minMatchCount: matchRule === 'Threshold' ? Number.parseInt(minMatchCount, 10) || 2 : null,
          expiresAt: null,
          requireApproval,
          iconUrl: null,
        },
      });

      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось создать доску.'));
      }
      return response.data;
    },
    onSuccess: (created: BoardDetailDto) => {
      setFeedbackError(null);
      setName('');
      setDescription('');
      setShowCreate(false);
      void queryClient.invalidateQueries({ queryKey: ['boards'] });
      onSelectBoard(created.id);
    },
    onError: (err: unknown) => {
      setFeedbackError(err instanceof Error ? err.message : 'Ошибка создания доски.');
    },
  });

  const joinMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.POST('/api/boards/join', {
        body: { inviteCode: inviteCode.trim().toUpperCase() },
      });

      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Неверный код приглашения или доска неактивна.'));
      }
      return response.data;
    },
    onSuccess: (joined: BoardDetailDto) => {
      setFeedbackError(null);
      setInviteCode('');
      void queryClient.invalidateQueries({ queryKey: ['boards'] });
      onSelectBoard(joined.id);
    },
    onError: (err: unknown) => {
      setFeedbackError(err instanceof Error ? err.message : 'Ошибка присоединения к доске.');
    },
  });

  function handleCreate(e: FormEvent) {
    e.preventDefault();
    if (!name.trim()) {
      setFeedbackError('Введите название доски.');
      return;
    }
    createMutation.mutate();
  }

  function handleJoin(e: FormEvent) {
    e.preventDefault();
    if (!inviteCode.trim()) {
      return;
    }
    joinMutation.mutate();
  }

  return (
    <div className="mx-auto min-h-[var(--sm-viewport-height)] max-w-2xl px-4 pb-8 pt-4">
      <header className="flex items-center justify-between gap-3 pb-4">
        <div>
          <h1 className="text-2xl font-extrabold tracking-tight">SpotMatch</h1>
          <p className="text-xs text-[var(--sm-hint)]">
            {user?.firstName} {user?.username ? `(@${user.username})` : ''}
          </p>
        </div>
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={() => setShowCreate((prev) => !prev)}
            className="rounded-xl bg-[var(--sm-accent)] px-3.5 py-2 text-xs font-semibold text-[var(--sm-accent-text)] transition hover:opacity-90"
          >
            {showCreate ? 'Закрыть' : '+ Новая доска'}
          </button>
          {!isTma && (
            <button
              type="button"
              onClick={logout}
              className="rounded-xl border border-white/10 px-3 py-2 text-xs text-[var(--sm-hint)] hover:text-white"
            >
              Выйти
            </button>
          )}
        </div>
      </header>

      {feedbackError && (
        <div role="alert" className="mb-4 rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-xs text-rose-300">
          {feedbackError}
        </div>
      )}

      {showCreate && (
        <form onSubmit={handleCreate} className="mb-5 space-y-4 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-4">
          <h2 className="text-base font-bold">Создать доску</h2>

          <div>
            <span className="text-xs text-[var(--sm-hint)]">Быстрый выбор категории</span>
            <div className="mt-2 flex flex-wrap gap-2">
              {CATEGORY_PRESETS.map((preset) => (
                <button
                  key={preset}
                  type="button"
                  onClick={() => setCategory(preset)}
                  className={`rounded-full px-3 py-1.5 text-xs font-semibold transition ${
                    category === preset
                      ? 'bg-[var(--sm-accent)] text-[var(--sm-accent-text)]'
                      : 'border border-white/10 bg-black/20 text-[var(--sm-hint)]'
                  }`}
                >
                  {preset}
                </button>
              ))}
            </div>
          </div>

          <div className="grid gap-3 sm:grid-cols-2">
            <label className="block text-xs">
              <span className="text-[var(--sm-hint)]">Название доски</span>
              <input
                type="text"
                value={name}
                onChange={(e) => setName(e.target.value)}
                required
                placeholder="Например, Пятничный ужин"
                className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2.5 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
              />
            </label>
            <label className="block text-xs">
              <span className="text-[var(--sm-hint)]">Категория (своя или пресет)</span>
              <input
                type="text"
                value={category}
                onChange={(e) => setCategory(e.target.value)}
                required
                className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2.5 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
              />
            </label>
          </div>

          <label className="block text-xs">
            <span className="text-[var(--sm-hint)]">Описание</span>
            <input
              type="text"
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="Опционально"
              className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2.5 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
            />
          </label>

          <div className="grid gap-3 sm:grid-cols-2">
            <label className="block text-xs">
              <span className="text-[var(--sm-hint)]">Правило мэтча</span>
              <select
                value={matchRule}
                onChange={(e) => setMatchRule(e.target.value as MatchRule)}
                className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2.5 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
              >
                <option value="Majority">Большинство (Majority)</option>
                <option value="Unanimous">Единогласно (Unanimous)</option>
                <option value="Threshold">Порог голосов (Threshold)</option>
              </select>
            </label>

            {matchRule === 'Threshold' && (
              <label className="block text-xs">
                <span className="text-[var(--sm-hint)]">Минимум голосов «Да»</span>
                <input
                  type="number"
                  min={2}
                  max={50}
                  value={minMatchCount}
                  onChange={(e) => setMinMatchCount(e.target.value)}
                  className="mt-1 w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2.5 text-sm text-[var(--sm-text)] outline-none focus:border-indigo-400"
                />
              </label>
            )}
          </div>

          <label className="flex items-center gap-2 text-xs text-[var(--sm-text)]">
            <input
              type="checkbox"
              checked={requireApproval}
              onChange={(e) => setRequireApproval(e.target.checked)}
              className="h-4 w-4 rounded accent-indigo-500"
            />
            Включить премодерацию мест администраторами
          </label>

          <button
            type="submit"
            disabled={createMutation.isPending}
            className="w-full rounded-xl bg-[var(--sm-accent)] px-4 py-3 text-sm font-semibold text-[var(--sm-accent-text)] disabled:opacity-50"
          >
            {createMutation.isPending ? 'Создаём...' : 'Создать доску'}
          </button>
        </form>
      )}

      <form onSubmit={handleJoin} className="mb-5 flex gap-2 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-3">
        <input
          type="text"
          value={inviteCode}
          onChange={(e) => setInviteCode(e.target.value.toUpperCase())}
          placeholder="Инвайт-код (8 символов)"
          maxLength={12}
          aria-label="Код приглашения"
          className="flex-1 rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm font-mono uppercase tracking-wider text-[var(--sm-text)] outline-none focus:border-indigo-400"
        />
        <button
          type="submit"
          disabled={joinMutation.isPending || !inviteCode.trim()}
          className="rounded-xl bg-white/10 px-4 py-2 text-xs font-semibold hover:bg-white/20 disabled:opacity-50"
        >
          {joinMutation.isPending ? 'Вход...' : 'Войти'}
        </button>
      </form>

      <section className="space-y-3">
        <h2 className="text-xs font-semibold uppercase tracking-wider text-[var(--sm-hint)]">
          Ваши доски
        </h2>

        {boardsQuery.isLoading && (
          <div className="space-y-3">
            {[1, 2, 3].map((idx) => (
              <div key={idx} className="h-20 animate-pulse rounded-2xl bg-white/10" />
            ))}
          </div>
        )}

        {boardsQuery.error && (
          <div className="rounded-2xl border border-rose-500/30 bg-rose-500/10 p-4 text-xs text-rose-300">
            {boardsQuery.error.message}
          </div>
        )}

        {!boardsQuery.isLoading && boardsQuery.data?.length === 0 && (
          <div className="rounded-2xl border border-dashed border-white/15 p-8 text-center">
            <p className="text-sm font-semibold">Пока нет досок</p>
            <p className="mt-1 text-xs text-[var(--sm-hint)]">
              Создайте первую доску за один клик или введите инвайт-код от друзей.
            </p>
          </div>
        )}

        {boardsQuery.data?.map((board: BoardSummaryDto) => (
          <button
            key={board.id}
            type="button"
            onClick={() => onSelectBoard(board.id)}
            className="flex w-full items-center justify-between gap-3 rounded-2xl border border-white/10 bg-[var(--sm-surface)] p-4 text-left transition hover:border-indigo-400/50 active:scale-[0.99]"
          >
            {board.iconUrl ? (
              <img
                src={board.iconUrl}
                alt={board.name}
                className="h-11 w-11 shrink-0 rounded-xl object-cover"
              />
            ) : (
              <div
                aria-hidden="true"
                className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-gradient-to-br from-indigo-500/40 to-fuchsia-500/30 text-base font-extrabold text-indigo-100"
              >
                {board.name.slice(0, 1).toUpperCase() || 'S'}
              </div>
            )}
            <div className="min-w-0 flex-1">
              <div className="flex items-center gap-2">
                <span className="rounded-full bg-indigo-500/15 px-2.5 py-0.5 text-[11px] font-semibold text-indigo-300">
                  {board.category}
                </span>
                {board.isArchived && (
                  <span className="rounded-full bg-zinc-700 px-2 py-0.5 text-[10px] font-medium text-zinc-300">
                    Архив
                  </span>
                )}
              </div>
              <h3 className="mt-1.5 truncate text-base font-bold">{board.name}</h3>
              <p className="mt-0.5 text-xs text-[var(--sm-hint)]">
                Правило: {board.matchRule} · Участников: {board.memberCount} · Роль: {board.role}
              </p>
            </div>
            <span className="text-lg text-[var(--sm-hint)]" aria-hidden="true">→</span>
          </button>
        ))}
      </section>
    </div>
  );
}
