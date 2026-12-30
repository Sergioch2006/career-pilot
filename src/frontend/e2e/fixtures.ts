import { test as base, expect, type Page, type Route } from '@playwright/test';

/**
 * Fixture de API mockada (CaseFlow QA Lab): toda chamada /api/** é
 * interceptada no navegador e respondida por estado em memória, criado
 * fresco por teste. Nada chega ao backend real, nenhum dado do usuário é
 * lido ou alterado e nenhuma chamada de IA é disparada (custo US$ 0).
 *
 * O estado é mutável de propósito: mudar o funil ou salvar uma tentativa
 * persiste entre reloads dentro do mesmo teste, como no backend real.
 * Requisições inesperadas respondem 404 e ficam registradas em
 * `api.unexpected` para o teste falhar com diagnóstico, não em silêncio.
 */

export interface RecordedRequest {
  method: string;
  path: string;
  body: unknown;
}

export interface MockApi {
  requests: RecordedRequest[];
  unexpected: RecordedRequest[];
  /** Requisições que escrevem no perfil (devem ser zero na Preparação). */
  profileMutations: () => RecordedRequest[];
}

const profile = {
  id: 5,
  sourceType: 'text',
  sourceFileName: null,
  fullName: 'Perfil de Teste',
  email: null,
  characterCount: 1200,
  rawText: 'Inventário fictício usado só pela suíte E2E.',
  createdAt: '2026-12-27T12:00:00Z',
  updatedAt: '2026-12-27T12:00:00Z',
  isActive: true,
};

function makeJob() {
  return {
    id: 101,
    title: 'Senior .NET Developer (E2E)',
    company: 'Acme',
    url: 'https://example.com/jobs/101',
    description: 'Vaga fictícia da suíte E2E: .NET, React, Python.',
    fitScore: 87,
    analysisStatus: 'UpToDate',
    userProfileId: 5,
    userProfileName: 'Perfil de Teste',
    fitAnalysis: {
      match_score: 87,
      justificativa: 'Match forte em .NET e React (fixture E2E).',
      pontos_fortes: ['ASP.NET Core em produção', 'React com TypeScript'],
      gaps_e_estudos: [
        {
          topico: 'AKS',
          prioridade: 'alta',
          plano_estudo: 'Estudar Container Apps e AKS (fixture E2E).',
        },
      ],
      resposta_recrutador: 'Olá, obrigado pelo contato (fixture E2E).',
      carta_apresentacao:
        'Prezada equipe,\n\nCarta persistida da fixture E2E, sem nova chamada.',
    },
    createdAt: '2026-12-28T12:00:00Z',
    sourceMailbox: 'Gmail',
    sourcePlatform: 'LinkedIn',
    sourceMessageDate: '2026-12-28T11:39:00Z',
    sourceSubject: 'Alerta de vaga (fixture E2E)',
    pipelineStatus: 'Nova',
    workModel: 'Remoto',
    seniorityLevel: 'Sênior',
    contractType: 'PJ',
    jobLanguage: 'pt-BR',
    triageVerdict: 'Elegível',
    triageReason: null,
  };
}

const atsPreview = {
  fileName: 'Curriculo_ATS_Teste.pdf',
  language: 'pt',
  html: '<html><body><h1>Perfil de Teste</h1><p>Preview ATS fictício da suíte E2E.</p></body></html>',
  fromCache: true,
  generatedAt: '2026-12-28T19:00:00Z',
  coverage: {
    keywordsTotal: 10,
    keywordsPresent: 8,
    missingKeywords: ['AKS'],
    missingButInInventory: ['Python'],
    evidenceAdvisory: {
      provider: 'Kev',
      available: true,
      reason: null,
      items: [
        { term: 'Python', probability: 0.93, verdict: 'evidenced' },
        { term: 'AKS', probability: 0.12, verdict: 'not_evidenced' },
      ],
    },
    skillsCount: 28,
    experiencesCount: 9,
    bulletsCount: 27,
    projectsCount: 0,
    profileQaSelected: 2,
    profileQaTotal: 4,
  },
};

const telemetry = {
  summary: {
    totalExecutions: 2,
    totalInputTokens: 12000,
    totalOutputTokens: 3000,
    totalEstimatedCostUsd: 0.02725,
    avgLatencyMs: 15000,
  },
  logs: [
    {
      id: 2,
      operation: 'AtsResume',
      jobOfferId: 101,
      provider: 'GoogleHelium',
      model: 'gemini-helium',
      usedFallback: true,
      latencyMs: 10100,
      inputTokens: 6255,
      outputTokens: 2216,
      totalTokens: 8471,
      estimatedCostUsd: 0.026,
      success: true,
      createdAt: '2026-12-28T20:00:00Z',
    },
    {
      id: 1,
      operation: 'AtsResume',
      jobOfferId: 101,
      provider: 'QwenAts',
      model: 'qwen4-35b-a3b',
      usedFallback: false,
      latencyMs: 21000,
      inputTokens: 5745,
      outputTokens: 784,
      totalTokens: 6529,
      estimatedCostUsd: 0.00125,
      success: true,
      createdAt: '2026-12-28T19:00:00Z',
    },
  ],
};

function makePrepQuestion() {
  return {
    id: 201,
    question: 'Conte um caso em que você otimizou uma consulta lenta em produção.',
    topic: 'performance',
    source: 'manual',
    jobOfferId: null,
    jobTitle: null,
    gapTopic: null,
    language: 'pt-BR',
    status: 'Pendente',
    createdAt: '2026-12-28T12:00:00Z',
    attempts: [] as Array<Record<string, unknown>>,
  };
}

function makeStudyTopics() {
  return [
    {
      id: 401,
      slug: 'kubernetes',
      title: 'Kubernetes',
      gapDescription: 'Deployments, services, probes e Helm (fixture E2E).',
      prepTopic: 'kubernetes',
      status: 'NaoIniciado',
      sortOrder: 0,
      resources: [
        {
          id: 411,
          title: 'FullCycle - Iniciando com Kubernetes',
          url: 'https://www.youtube.com/watch?v=IeB9_PSGp6k',
          sortOrder: 0,
        },
      ],
      questionsTotal: 4,
      questionsAnswered: 2,
      questionsEvaluated: 1,
      progressPercent: 50,
    },
    {
      id: 402,
      slug: 'kafka',
      title: 'Kafka',
      gapDescription: 'Partições e consumer groups (fixture E2E).',
      prepTopic: 'kafka',
      status: 'Estudando',
      sortOrder: 1,
      resources: [],
      questionsTotal: 0,
      questionsAnswered: 0,
      questionsEvaluated: 0,
      progressPercent: 0,
    },
  ];
}

const rubricJson = JSON.stringify({
  dimensoes: {
    fundamentacao: { nota: 4, justificativa: 'Contexto e ação claros (fixture E2E).' },
    estrutura: { nota: 4 },
    especificidade: { nota: 5 },
    concisao: { nota: 3 },
  },
  pontos_fortes: ['Resultado quantificado'],
  melhorias: ['Citar o índice criado'],
});

/**
 * Relatório do ATS Checker (spec 001) na fixture: score fixo, um check de
 * cada status, heurística de layout rotulada e keywords só quando a vaga
 * vai no multipart — como no backend real.
 */
function makeAtsCheckerReport(withJob: boolean) {
  const checks = [
    {
      code: 'extractable_text',
      status: 'pass',
      heuristic: false,
      evidence: { words: 913, characters: 6120, pagesWithText: 2, pages: 2 },
      items: [] as string[],
    },
    {
      code: 'layout_columns',
      status: 'warn',
      heuristic: true,
      evidence: { pagesWithColumns: 1, pages: 2 },
      items: [] as string[],
    },
    {
      code: 'contact_phone',
      status: 'fail',
      heuristic: false,
      evidence: { phones: 0 },
      items: [] as string[],
    },
  ];
  if (withJob) {
    checks.push({
      code: 'keywords',
      status: 'warn',
      heuristic: false,
      evidence: { total: 12, present: 9, missing: 3, coveragePercent: 75 },
      items: ['Kafka'],
    });
  }
  return {
    score: 82,
    pageCount: 2,
    wordCount: 913,
    fileSizeBytes: 184320,
    jobId: withJob ? 101 : null,
    keywords: withJob ? { total: 12, present: 9, missing: ['Kafka'] } : null,
    checks,
    generatedAt: '2026-12-30T15:00:00Z',
  };
}

const generatedCoverLetter =
  'Dear Hiring Team,\n\nGenerated cover letter from the E2E fixture.';

async function installMockApi(page: Page): Promise<MockApi> {
  const requests: RecordedRequest[] = [];
  const unexpected: RecordedRequest[] = [];
  const job = makeJob();
  const prepQuestion = makePrepQuestion();
  const studyTopics = makeStudyTopics();

  const json = (route: Route, body: unknown, status = 200) =>
    route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });

  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const method = request.method();
    const path = new URL(request.url()).pathname;
    let body: unknown = null;
    try {
      body = request.postDataJSON();
    } catch {
      body = request.postData();
    }
    const recorded = { method, path, body };
    requests.push(recorded);

    if (method === 'GET' && path === '/api/profiles/latest') return json(route, profile);
    if (method === 'GET' && path === '/api/profiles') return json(route, [profile]);
    if (method === 'GET' && path === '/api/profile/qa') return json(route, []);
    if (method === 'GET' && path === '/api/jobs') return json(route, [job]);
    if (method === 'GET' && path === '/api/milestones') return json(route, []);
    if (method === 'GET' && path === '/api/telemetry/logs') return json(route, telemetry);
    if (method === 'GET' && path === '/api/prep/questions') return json(route, [prepQuestion]);
    if (method === 'GET' && path === '/api/prep/promotions') return json(route, []);
    if (method === 'GET' && path === '/api/prep/study-plan') return json(route, studyTopics);

    const studyTopicMatch = path.match(/^\/api\/prep\/study-plan\/(\d+)$/);
    if (method === 'PATCH' && studyTopicMatch) {
      const topic = studyTopics.find((item) => item.id === Number(studyTopicMatch[1]));
      if (!topic) return json(route, { error: 'Tópico não encontrado' }, 404);
      const status = (body as { status: string }).status;
      if (!['NaoIniciado', 'Estudando', 'Atestado'].includes(status)) {
        return json(route, { error: `Status inválido: ${status}` }, 400);
      }
      topic.status = status;
      return json(route, topic);
    }

    if (method === 'PATCH' && path === `/api/jobs/${job.id}/pipeline-status`) {
      job.pipelineStatus = (body as { status: string }).status;
      return json(route, job);
    }

    if (method === 'POST' && path === `/api/jobs/${job.id}/ats-resume`) {
      const format = (body as { format: string }).format;
      if (format === 'preview') return json(route, atsPreview);
      return route.fulfill({
        status: 200,
        contentType: 'application/pdf',
        headers: {
          'content-disposition': 'attachment; filename="Curriculo_ATS_Teste.pdf"',
        },
        body: Buffer.from('%PDF-1.4 fixture E2E\n%%EOF\n'),
      });
    }

    if (method === 'POST' && path === `/api/prep/questions/${prepQuestion.id}/attempts`) {
      prepQuestion.status = 'Respondida';
      prepQuestion.attempts = [
        {
          id: 301,
          answer: (body as { answer: string }).answer,
          submittedAt: '2026-12-28T20:30:00Z',
          evaluationJson: null,
          evaluatedAt: null,
          evaluationProvider: null,
          evaluationModel: null,
        },
      ];
      return json(route, prepQuestion);
    }

    if (method === 'POST' && path === '/api/prep/attempts/301/evaluate') {
      prepQuestion.attempts = prepQuestion.attempts.map((attempt) => ({
        ...attempt,
        evaluationJson: rubricJson,
        evaluatedAt: '2026-12-28T20:31:00Z',
        evaluationProvider: 'Magnitude',
        evaluationModel: 'modelo-local-teste',
      }));
      return json(route, prepQuestion);
    }

    if (method === 'POST' && path === '/api/ats-checker') {
      // Multipart: o corpo bruto traz filename e, quando escolhido, jobId.
      const raw = typeof body === 'string' ? body : '';
      if (raw.includes('invalido.pdf')) {
        return json(route, { error: 'Arquivo não é um PDF.', code: 'not_a_pdf' }, 400);
      }
      return json(route, makeAtsCheckerReport(raw.includes('name="jobId"')));
    }

    if (method === 'POST' && path === `/api/jobs/${job.id}/cover-letter`) {
      // Persiste no estado mockado como o backend: reabrir lê a carta nova.
      job.fitAnalysis.carta_apresentacao = generatedCoverLetter;
      return json(route, {
        jobId: job.id,
        language: 'en',
        coverLetter: generatedCoverLetter,
        removedUnevidencedTerms: ['AKS'],
        generatedAt: '2026-12-30T15:00:00Z',
      });
    }

    unexpected.push(recorded);
    return json(route, { error: `Mock E2E sem rota para ${method} ${path}` }, 404);
  });

  return {
    requests,
    unexpected,
    profileMutations: () =>
      requests.filter(
        (r) =>
          r.method !== 'GET' &&
          (r.path.startsWith('/api/profiles') || r.path.startsWith('/api/profile')),
      ),
  };
}

export const test = base.extend<{ api: MockApi }>({
  // auto: o mock instala mesmo em teste que não pede `api` — sem isso, um
  // spec esquecido bateria no backend/dados reais em silêncio.
  api: [
    async ({ page }, use) => {
      const api = await installMockApi(page);
      await use(api);
      // Nenhuma chamada pode escapar do mock sem o teste perceber.
      expect(api.unexpected, 'chamadas /api sem mock na suíte E2E').toEqual([]);
    },
    { auto: true },
  ],
});

export { expect };
