import { describe, expect, it } from 'vitest';
import enUS from './en-US.json';
import ptBR from './pt-BR.json';

function flattenKeys(value: unknown, prefix = ''): string[] {
  if (typeof value !== 'object' || value === null) return [prefix];
  return Object.entries(value as Record<string, unknown>).flatMap(([key, child]) =>
    flattenKeys(child, prefix ? `${prefix}.${key}` : key),
  );
}

describe('paridade i18n', () => {
  it('pt-BR e en-US têm exatamente as mesmas chaves', () => {
    expect(flattenKeys(ptBR).sort()).toEqual(flattenKeys(enUS).sort());
  });
});
