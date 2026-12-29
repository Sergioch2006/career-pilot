import { describe, expect, it } from 'vitest';
import { countJobsByPipeline, filterJobsByPipeline, rankMilestonesForJob, safePublicUrl } from './jobs';

describe('safePublicUrl', () => {
  it('aceita http e https', () => {
    expect(safePublicUrl('https://example.com/jobs/1')).toBe('https://example.com/jobs/1');
    expect(safePublicUrl('http://example.com')).toBe('http://example.com/');
  });

  it('rejeita esquemas perigosos e lixo', () => {
    expect(safePublicUrl('javascript:alert(1)')).toBeNull();
    expect(safePublicUrl('data:text/html,<script>1</script>')).toBeNull();
    expect(safePublicUrl('file:///etc/passwd')).toBeNull();
    expect(safePublicUrl('não é url')).toBeNull();
    expect(safePublicUrl(null)).toBeNull();
    expect(safePublicUrl(undefined)).toBeNull();
    expect(safePublicUrl('')).toBeNull();
  });
});

describe('filtro do funil', () => {
  const jobs = [
    { pipelineStatus: 'Nova' },
    { pipelineStatus: 'Candidatado' },
    { pipelineStatus: null },
    { pipelineStatus: 'Candidatado' },
  ];

  it('all retorna tudo', () => {
    expect(filterJobsByPipeline(jobs, 'all')).toHaveLength(4);
  });

  it('filtra pelo status exato', () => {
    expect(filterJobsByPipeline(jobs, 'Candidatado')).toHaveLength(2);
  });

  it('status nulo conta como Nova (legado pré-Fase 2)', () => {
    expect(filterJobsByPipeline(jobs, 'Nova')).toHaveLength(2);
    expect(countJobsByPipeline(jobs, 'Nova')).toBe(2);
    expect(countJobsByPipeline(jobs, 'Oferta')).toBe(0);
  });
});

describe('rankMilestonesForJob', () => {
  const milestones = [
    { title: 'RAG Local com SQLite', description: 'x', category: 'Dados', tags: 'SQLite, EF Core, RAG Local' },
    { title: 'Orquestração MCP', description: 'x', category: 'IA & Agentes', tags: 'MCP, Tool Calling' },
    { title: 'Evaluation Gates com xUnit', description: 'x', category: 'QA', tags: 'xUnit, Testes Automatizados' },
  ];

  it('ordena por relevancia e marca gap coberto', () => {
    const ranked = rankMilestonesForJob(milestones, {
      title: 'Dev .NET',
      description: 'APIs com EF Core e testes automatizados',
      requirements: { stack: ['C#', 'EF Core'] },
      fitAnalysis: { gaps_e_estudos: [{ topico: 'Testes automatizados com xUnit' }] },
    });
    expect(ranked[0].milestone.title).toContain('xUnit');
    expect(ranked[0].matchedGaps).toEqual(['Testes automatizados com xUnit']);
    expect(ranked.find((r) => r.milestone.title.includes('MCP'))?.score).toBe(0);
  });
});
