import { useEffect, useState, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import {
  apiClient,
  extractApiError,
  type BoardDetailDto,
  type BoardMemberDto,
  type BoardRole,
  type MatchRule,
} from '../api/client';

interface BoardSettingsModalProps {
  board: BoardDetailDto;
  currentTelegramId: number;
  isAdmin: boolean;
  onClose: () => void;
  onLeftBoard: () => void;
  onNotice: (message: string) => void;
  onError: (message: string) => void;
}

export function BoardSettingsModal({
  board,
  currentTelegramId,
  isAdmin,
  onClose,
  onLeftBoard,
  onNotice,
  onError,
}: BoardSettingsModalProps) {
  const queryClient = useQueryClient();
  const [name, setName] = useState(board.name);
  const [description, setDescription] = useState(board.description ?? '');
  const [category, setCategory] = useState(board.category);
  const [matchRule, setMatchRule] = useState<MatchRule>(board.matchRule);
  const [minMatchCount, setMinMatchCount] = useState(String(board.minMatchCount ?? 2));
  const [requireApproval, setRequireApproval] = useState(board.requireApproval);
  const [isArchived, setIsArchived] = useState(board.isArchived);

  useEffect(() => {
    setName(board.name);
    setDescription(board.description ?? '');
    setCategory(board.category);
    setMatchRule(board.matchRule);
    setMinMatchCount(String(board.minMatchCount ?? 2));
    setRequireApproval(board.requireApproval);
    setIsArchived(board.isArchived);
  }, [board]);

  const updateMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.PATCH('/api/boards/{boardId}', {
        params: { path: { boardId: board.id } },
        body: {
          name: name.trim(),
          description: description.trim() || null,
          category: category.trim() || board.category,
          matchRule,
          minMatchCount: matchRule === 'Threshold' ? Number.parseInt(minMatchCount, 10) || 2 : null,
          expiresAt: board.expiresAt,
          requireApproval,
          iconUrl: board.iconUrl,
          isArchived,
          version: board.version,
        },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось обновить настройки.'));
      }
      return response.data;
    },
    onSuccess: () => {
      onNotice('Настройки доски обновлены.');
      void queryClient.invalidateQueries({ queryKey: ['board', board.id] });
      void queryClient.invalidateQueries({ queryKey: ['boards'] });
      onClose();
    },
    onError: (err: unknown) => {
      void queryClient.invalidateQueries({ queryKey: ['board', board.id] });
      onError(err instanceof Error ? err.message : 'Конфликт обновления доски.');
    },
  });

  const rotateMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.POST('/api/boards/{boardId}/invite-code/rotate', {
        params: { path: { boardId: board.id } },
      });
      if (response.error || !response.data) {
        throw new Error(extractApiError(response.error, 'Не удалось обновить код.'));
      }
      return response.data;
    },
    onSuccess: () => {
      onNotice('Новый инвайт-код создан.');
      void queryClient.invalidateQueries({ queryKey: ['board', board.id] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка ротации кода.');
    },
  });

  const roleMutation = useMutation({
    mutationFn: async ({ telegramId, role }: { telegramId: number; role: BoardRole }) => {
      const response = await apiClient.PATCH('/api/boards/{boardId}/members/{telegramId}/role', {
        params: { path: { boardId: board.id, telegramId } },
        body: { role },
      });
      if (response.error) {
        throw new Error(extractApiError(response.error, 'Не удалось изменить роль.'));
      }
    },
    onSuccess: () => {
      onNotice('Роль участника обновлена.');
      void queryClient.invalidateQueries({ queryKey: ['board', board.id] });
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка смены роли.');
    },
  });

  const leaveMutation = useMutation({
    mutationFn: async () => {
      const response = await apiClient.DELETE('/api/boards/{boardId}/members/me', {
        params: { path: { boardId: board.id } },
      });
      if (response.error) {
        throw new Error(extractApiError(response.error, 'Не удалось покинуть доску.'));
      }
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['boards'] });
      onLeftBoard();
    },
    onError: (err: unknown) => {
      onError(err instanceof Error ? err.message : 'Ошибка выхода из доски.');
    },
  });

  function handleSave(e: FormEvent) {
    e.preventDefault();
    updateMutation.mutate();
  }

  async function handleCopyInvite() {
    if (typeof navigator !== 'undefined' && navigator.clipboard) {
      await navigator.clipboard.writeText(board.inviteCode);
      onNotice(`Код ${board.inviteCode} скопирован.`);
    }
  }

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="board-settings-title"
      className="fixed inset-0 z-50 flex items-end justify-center bg-black/70 p-0 sm:items-center sm:p-4"
    >
      <div className="max-h-[90dvh] w-full max-w-lg overflow-y-auto rounded-t-3xl border border-white/10 bg-[var(--sm-surface)] p-5 sm:rounded-3xl">
        <div className="flex items-center justify-between pb-3">
          <h2 id="board-settings-title" className="text-lg font-bold">Настройки доски</h2>
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg px-2.5 py-1 text-sm text-[var(--sm-hint)] hover:bg-white/10"
          >
            ✕
          </button>
        </div>

        <div className="mb-4 flex items-center justify-between gap-2 rounded-2xl border border-white/10 bg-black/25 p-3">
          <div>
            <span className="text-[11px] text-[var(--sm-hint)]">Инвайт-код</span>
            <p className="font-mono text-base font-bold tracking-widest">{board.inviteCode}</p>
          </div>
          <div className="flex gap-2">
            <button
              type="button"
              onClick={() => void handleCopyInvite()}
              className="rounded-xl bg-white/10 px-3 py-1.5 text-xs font-semibold hover:bg-white/20"
            >
              Копировать
            </button>
            {isAdmin && (
              <button
                type="button"
                disabled={rotateMutation.isPending}
                onClick={() => rotateMutation.mutate()}
                className="rounded-xl bg-indigo-500/20 px-3 py-1.5 text-xs font-semibold text-indigo-300"
              >
                Обновить
              </button>
            )}
          </div>
        </div>

        {isAdmin && (
          <form onSubmit={handleSave} className="space-y-3 border-b border-white/10 pb-4">
            <input
              type="text"
              value={name}
              onChange={(e) => setName(e.target.value)}
              required
              placeholder="Название доски"
              className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)]"
            />
            <div className="grid grid-cols-2 gap-3">
              <input
                type="text"
                value={category}
                onChange={(e) => setCategory(e.target.value)}
                required
                placeholder="Категория"
                className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)]"
              />
              <select
                value={matchRule}
                onChange={(e) => setMatchRule(e.target.value as MatchRule)}
                className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)]"
              >
                <option value="Majority">Majority</option>
                <option value="Unanimous">Unanimous</option>
                <option value="Threshold">Threshold</option>
              </select>
            </div>

            {matchRule === 'Threshold' && (
              <input
                type="number"
                min={2}
                max={50}
                value={minMatchCount}
                onChange={(e) => setMinMatchCount(e.target.value)}
                placeholder="Минимум голосов Да"
                className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)]"
              />
            )}

            <input
              type="text"
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="Описание"
              className="w-full rounded-xl border border-white/10 bg-black/30 px-3 py-2 text-sm text-[var(--sm-text)]"
            />

            <label className="flex items-center gap-2 text-xs">
              <input
                type="checkbox"
                checked={requireApproval}
                onChange={(e) => setRequireApproval(e.target.checked)}
              />
              Премодерация новых мест
            </label>

            <label className="flex items-center gap-2 text-xs text-amber-300">
              <input
                type="checkbox"
                checked={isArchived}
                onChange={(e) => setIsArchived(e.target.checked)}
              />
              Архивировать доску (только чтение)
            </label>

            <button
              type="submit"
              disabled={updateMutation.isPending}
              className="w-full rounded-xl bg-[var(--sm-accent)] py-2.5 text-sm font-semibold text-[var(--sm-accent-text)]"
            >
              {updateMutation.isPending ? 'Сохранение...' : 'Сохранить изменения'}
            </button>
          </form>
        )}

        <div className="mt-4 space-y-2">
          <h3 className="text-xs font-semibold uppercase tracking-wider text-[var(--sm-hint)]">
            Участники ({board.members.length})
          </h3>
          {board.members.map((member: BoardMemberDto) => (
            <div key={member.telegramId} className="flex items-center justify-between rounded-xl bg-black/20 px-3 py-2 text-xs">
              <span>
                ID {member.telegramId} {member.telegramId === currentTelegramId ? '(Вы)' : ''}
              </span>
              <div className="flex items-center gap-2">
                <span className="font-semibold text-indigo-300">{member.role}</span>
                {isAdmin && member.telegramId !== currentTelegramId && (
                  <button
                    type="button"
                    disabled={roleMutation.isPending}
                    onClick={() =>
                      roleMutation.mutate({
                        telegramId: member.telegramId,
                        role: member.role === 'Admin' ? 'Member' : 'Admin',
                      })
                    }
                    className="rounded-lg bg-white/10 px-2 py-1 text-[11px] hover:bg-white/20"
                  >
                    {member.role === 'Admin' ? 'Сделать Member' : 'Сделать Admin'}
                  </button>
                )}
              </div>
            </div>
          ))}
        </div>

        <button
          type="button"
          disabled={leaveMutation.isPending}
          onClick={() => leaveMutation.mutate()}
          className="mt-5 w-full rounded-xl border border-rose-500/40 bg-rose-500/10 py-2.5 text-xs font-bold text-rose-300 hover:bg-rose-500/20"
        >
          Покинуть доску
        </button>
      </div>
    </div>
  );
}
