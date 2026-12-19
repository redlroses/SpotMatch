import { describe, expect, it } from 'vitest';
import { getMergedCategoryPresets, getMergedTagPresets } from '../categoryPresets';

describe('categoryPresets', () => {
  it('merges dynamic board categories and tags ahead of defaults without duplicates', () => {
    const categories = getMergedCategoryPresets('Food', ['Рамен', 'Пекарня', '  рамен  ']);
    expect(categories[0]).toBe('Рамен');
    expect(categories[1]).toBe('Пекарня');
    expect(categories.filter((c) => c.toLowerCase() === 'рамен')).toHaveLength(1);

    const tags = getMergedTagPresets('Travel', ['Kyoto', 'iconic', 'KYOTO']);
    expect(tags[0]).toBe('kyoto');
    expect(tags[1]).toBe('iconic');
    expect(tags.filter((t) => t === 'kyoto')).toHaveLength(1);
    expect(tags.filter((t) => t === 'iconic')).toHaveLength(1);
  });

  it('falls back to general presets for custom board categories', () => {
    const tags = getMergedTagPresets('Custom Board', []);
    expect(tags).toContain('must-visit');
  });
});
