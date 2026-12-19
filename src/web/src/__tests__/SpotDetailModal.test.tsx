import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { SpotDetailModal, type SpotDetailItem } from '../components/SpotDetailModal';

const sampleSpot: SpotDetailItem = {
  id: 'spot-1',
  title: 'Kurasu Kyoto',
  locationLabel: 'Kyoto Station',
  category: 'Coffee',
  priceTier: 2,
  briefDescription: 'Specialty coffee roaster.',
  detailedDescription: 'Pour-over coffee and beans near Kyoto Station.',
  tags: ['coffee', 'specialty'],
  sourceUrl: 'https://www.instagram.com/reel/demo',
  latitude: 34.9858,
  longitude: 135.7588,
  searchName: 'Kurasu Kyoto Stand',
  photoUrls: ['https://example.com/photo1.webp'],
};

describe('SpotDetailModal', () => {
  it('renders spot details, tags, and media/map/search actions', () => {
    render(<SpotDetailModal spot={sampleSpot} onClose={vi.fn()} />);

    expect(screen.getByText('Kurasu Kyoto')).toBeInTheDocument();
    expect(screen.getByText('Specialty coffee roaster.')).toBeInTheDocument();
    expect(screen.getByText('Pour-over coffee and beans near Kyoto Station.')).toBeInTheDocument();
    expect(screen.getByText('#coffee')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Смотреть Reel/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /34\.9858, 135\.7588/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Kurasu Kyoto Stand/i })).toBeInTheDocument();
  });

  it('allows changing or clearing a vote via the re-vote menu', async () => {
    const onChangeVote = vi.fn(async () => undefined);
    const onClose = vi.fn();

    render(
      <SpotDetailModal
        spot={sampleSpot}
        currentVote="Yes"
        isActive
        onClose={onClose}
        onChangeVote={onChangeVote}
      />,
    );

    fireEvent.click(screen.getByRole('button', { name: /Передумать/i }));
    fireEvent.click(screen.getByRole('button', { name: /Вернуть в свайпы/i }));

    await waitFor(() => expect(onChangeVote).toHaveBeenCalledWith('clear'));
    await waitFor(() => expect(onClose).toHaveBeenCalledTimes(1));
  });
});
