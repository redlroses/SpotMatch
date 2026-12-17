import { useState } from 'react';
import { useAuth } from './hooks/useAuth';
import { AuthScreen } from './components/AuthScreen';
import { BoardsView } from './components/BoardsView';
import { BoardWorkspace } from './components/BoardWorkspace';

export function App() {
  const { user, isLoading } = useAuth();
  const [selectedBoardId, setSelectedBoardId] = useState<string | null>(null);

  if (isLoading || !user) {
    return <AuthScreen />;
  }

  if (selectedBoardId) {
    return (
      <BoardWorkspace
        boardId={selectedBoardId}
        onBack={() => setSelectedBoardId(null)}
      />
    );
  }

  return <BoardsView onSelectBoard={(boardId) => setSelectedBoardId(boardId)} />;
}
