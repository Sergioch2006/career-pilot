// Só http/https vira link clicável: URL vinda de anúncio/e-mail é entrada
// não confiável e nunca deve virar javascript:/data: no card.
export function safePublicUrl(value: string | null | undefined): string | null {
  if (!value) return null;
  try {
    const parsed = new URL(value);
    return parsed.protocol === 'http:' || parsed.protocol === 'https:' ? parsed.href : null;
  } catch {
    return null;
  }
}

export const PIPELINE_STATUSES = [
  'Nova',
  'Avaliando',
  'ProntaParaCandidatura',
  'Candidatado',
  'EmProcesso',
  'Oferta',
  'Rejeitada',
  'Descartada',
] as const;

export function pipelineStatusOf(job: { pipelineStatus?: string | null }): string {
  return job.pipelineStatus ?? 'Nova';
}

export function filterJobsByPipeline<T extends { pipelineStatus?: string | null }>(
  jobs: T[],
  filter: string,
): T[] {
  return filter === 'all' ? jobs : jobs.filter((job) => pipelineStatusOf(job) === filter);
}

export function countJobsByPipeline<T extends { pipelineStatus?: string | null }>(
  jobs: T[],
  status: string,
): number {
  return jobs.filter((job) => pipelineStatusOf(job) === status).length;
}

export interface RankedMilestone<T> {
  milestone: T;
  score: number;
  matchedTerms: string[];
  matchedGaps: string[];
}

const STOPWORDS = new Set([
  'para', 'com', 'sem', 'uma', 'das', 'dos', 'que', 'por', 'mais', 'como',
  'the', 'and', 'with', 'for', 'from', 'this', 'that', 'experiencia',
  'conhecimento', 'desenvolvimento', 'aplicacoes', 'sistemas', 'tecnico',
  'tecnica', 'tecnicos', 'tecnicas',
]);

function normalizeText(value: string): string {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();
}

function significantTokens(value: string): string[] {
  return normalizeText(value)
    .split(/[^a-z0-9+#.]+/)
    .map((token) => token.replace(/^\.+|\.+$/g, ''))
    .filter((token) => token.length >= 3 && !STOPWORDS.has(token));
}

/**
 * Ordena os aprendizados pela relevancia para ESTA vaga: tags do marco que
 * aparecem nos requisitos/descricao valem mais; sobreposicao com os gaps da
 * analise marca o marco como resposta a um gap. Score 0 = sem relacao
 * detectada (fica no grupo recolhido, nunca pre-selecionado).
 */
export function rankMilestonesForJob<
  T extends { title: string; description: string; category?: string | null; tags?: string | null },
>(
  milestones: T[],
  job: {
    title: string;
    description?: string | null;
    requirements?: { obrigatorios?: string[]; desejaveis?: string[]; stack?: string[] } | null;
    fitAnalysis?: { gaps_e_estudos?: { topico: string }[] } | null;
  },
): RankedMilestone<T>[] {
  const requirementText = normalizeText(
    [
      job.title,
      job.description ?? '',
      ...(job.requirements?.obrigatorios ?? []),
      ...(job.requirements?.desejaveis ?? []),
      ...(job.requirements?.stack ?? []),
    ].join(' '),
  );
  const gaps = job.fitAnalysis?.gaps_e_estudos ?? [];
  const gapTokenSets = gaps.map((gap) => new Set(significantTokens(gap.topico)));

  return milestones
    .map((milestone) => {
      const tags = (milestone.tags ?? '')
        .split(',')
        .map((tag) => tag.trim())
        .filter(Boolean);
      const matchedTerms: string[] = [];
      let score = 0;

      for (const tag of tags) {
        if (requirementText.includes(normalizeText(tag))) {
          score += 3;
          matchedTerms.push(tag);
        }
      }

      const milestoneTokens = new Set(
        significantTokens(`${milestone.title} ${milestone.category ?? ''} ${tags.join(' ')}`),
      );
      for (const token of milestoneTokens) {
        if (requirementText.includes(token)) score += 1;
      }

      const matchedGaps = gaps
        .filter((_, index) =>
          [...gapTokenSets[index]].some((token) => milestoneTokens.has(token)),
        )
        .map((gap) => gap.topico);
      score += matchedGaps.length * 2;

      return { milestone, score, matchedTerms, matchedGaps };
    })
    .sort((a, b) => b.score - a.score);
}
