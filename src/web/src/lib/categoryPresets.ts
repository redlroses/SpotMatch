interface CategoryPreset {
  categories: string[];
  tags: string[];
}

const PRESETS: Record<string, CategoryPreset> = {
  food: {
    categories: ['Ресторан', 'Кафе', 'Рамен', 'Бар', 'Стритфуд', 'Десерты'],
    tags: ['cozy', 'specialty', 'local', 'late-night', 'view', 'breakfast'],
  },
  dates: {
    categories: ['Ресторан', 'Бар', 'Прогулка', 'Кино', 'Смотровая', 'Спа'],
    tags: ['romantic', 'quiet', 'sunset', 'rooftop', 'evening', 'aesthetic'],
  },
  travel: {
    categories: ['Достопримечательность', 'Храм', 'Музей', 'Парк', 'Кафе', 'Смотровая'],
    tags: ['iconic', 'photo-spot', 'hidden-gem', 'nature', 'history', 'walk'],
  },
  activities: {
    categories: ['Квест', 'Спорт', 'Мастер-класс', 'Музей', 'Концерт', 'Парк'],
    tags: ['group', 'active', 'indoor', 'outdoor', 'weekend', 'fun'],
  },
  stays: {
    categories: ['Отель', 'Апартаменты', 'Рёкан', 'Хостел', 'Вилла', 'Глэмпинг'],
    tags: ['central', 'quiet', 'pool', 'breakfast', 'view', 'design'],
  },
  general: {
    categories: ['Еда', 'Прогулка', 'Культура', 'Развлечения', 'Бар', 'Вид'],
    tags: ['must-visit', 'local', 'cozy', 'photo-spot', 'weekend', 'hidden-gem'],
  },
};

function mergeUnique(primary: readonly string[], secondary: readonly string[], limit: number): string[] {
  const seen = new Set<string>();
  const result: string[] = [];

  for (const item of [...primary, ...secondary]) {
    const trimmed = item.trim();
    if (!trimmed) {
      continue;
    }

    const key = trimmed.toLowerCase();
    if (seen.has(key)) {
      continue;
    }

    seen.add(key);
    result.push(trimmed);
    if (result.length >= limit) {
      break;
    }
  }

  return result;
}

export function getMergedCategoryPresets(
  boardCategory: string,
  boardCategories: readonly string[] = [],
): string[] {
  const preset = PRESETS[boardCategory.trim().toLowerCase()] ?? PRESETS.general;
  return mergeUnique(boardCategories, preset.categories, 12);
}

export function getMergedTagPresets(
  boardCategory: string,
  boardTags: readonly string[] = [],
): string[] {
  const preset = PRESETS[boardCategory.trim().toLowerCase()] ?? PRESETS.general;
  const normalizedBoardTags = boardTags.map((tag) => tag.trim().toLowerCase());
  return mergeUnique(normalizedBoardTags, preset.tags, 14);
}
