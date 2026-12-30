export interface ProfileResponse {
  id: number;
  sourceType: string;
  sourceFileName: string | null;
  fullName: string | null;
  email: string | null;
  characterCount: number;
  rawText: string;
  createdAt: string;
  updatedAt: string;
  isActive?: boolean;
}

export interface ProfileQaItem {
  id: number;
  userProfileId: number;
  question: string;
  answer: string | null;
  category: string | null;
  createdAt: string;
  answeredAt: string | null;
}

export interface JobGapStudyItem {
  topico: string;
  prioridade: string;
  plano_estudo: string;
}

export interface JobFitAnalysis {
  match_score?: number;
  justificativa?: string;
  pontos_fortes?: string[];
  gaps_e_estudos?: JobGapStudyItem[];
  dossie_empresa?: {
    resumo?: string;
    cultura_e_missao?: string;
    ganchos_why_this_company?: string[];
  };
  vagas_similares_padroes?: string[];
  // Formato atual: uma única resposta. Objeto é o formato legado.
  resposta_recrutador?: string | { linkedin?: string; whatsapp?: string };
  // Carta de apresentação persistida (spec 002); reabrir não gera nova chamada.
  carta_apresentacao?: string;
}

export interface JobOfferResponse {
  id: number;
  title: string;
  company: string;
  url: string | null;
  description: string;
  fitScore: number | null;
  analysisStatus: 'UpToDate' | 'Reanalyzing' | 'Error' | string;
  userProfileId: number | null;
  userProfileName?: string | null;
  fitAnalysis: JobFitAnalysis | null;
  createdAt: string;
  externalId?: string | null;
  sourceMailbox?: string | null;
  sourcePlatform?: string | null;
  sourceMessageDate?: string | null;
  sourceSubject?: string | null;
  pipelineStatus?: string;
  workModel?: string | null;
  seniorityLevel?: string | null;
  contractType?: string | null;
  jobLanguage?: string | null;
  triageVerdict?: string | null;
  triageReason?: string | null;
}

export interface JobPipelineHistoryItem {
  id: number;
  jobOfferId: number;
  fromStatus: string | null;
  toStatus: string;
  note: string | null;
  changedAt: string;
}

export interface AiExecutionLogItem {
  id: number;
  operation: string;
  jobOfferId: number | null;
  provider: string;
  model: string;
  usedFallback: boolean;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  totalTokens: number;
  estimatedCostUsd: number;
  success: boolean;
  createdAt: string;
}

export interface TelemetryLogsResponse {
  summary: {
    totalExecutions: number;
    totalInputTokens: number;
    totalOutputTokens: number;
    totalEstimatedCostUsd: number;
    avgLatencyMs: number;
  };
  logs: AiExecutionLogItem[];
}

export interface ProjectMilestoneItem {
  id: number;
  title: string;
  description: string;
  category: string;
  tags: string | null;
  createdAt: string;
}

export interface AtsResumePreviewResponse {
  fileName: string;
  language: string;
  html: string;
  fromCache?: boolean;
  generatedAt?: string | null;
  coverage?: AtsCoverageReport | null;
}

export interface EvidenceAdvisoryItem {
  term: string;
  probability: number | null;
  verdict: 'evidenced' | 'not_evidenced' | 'unavailable' | string;
}

export interface EvidenceAdvisoryReport {
  provider: string;
  available: boolean;
  reason: string | null;
  items: EvidenceAdvisoryItem[];
}
export interface AtsCoverageReport {
  keywordsTotal: number;
  keywordsPresent: number;
  missingKeywords: string[];
  missingButInInventory?: string[];
  evidenceAdvisory?: EvidenceAdvisoryReport | null;
  skillsCount: number;
  experiencesCount: number;
  bulletsCount: number;
  projectsCount: number;
  profileQaSelected: number;
  profileQaTotal: number;
}

export interface PrepAttempt {
  id: number;
  answer: string;
  submittedAt: string;
  evaluationJson: string | null;
  evaluatedAt: string | null;
  evaluationProvider: string | null;
  evaluationModel: string | null;
}

export interface PrepQuestion {
  id: number;
  question: string;
  topic: string | null;
  source: string;
  jobOfferId: number | null;
  jobTitle: string | null;
  gapTopic: string | null;
  language: string;
  status: string;
  createdAt: string;
  attempts: PrepAttempt[];
}


export interface PrepPromotion {
  id: number;
  prepAttemptId: number;
  question: string;
  proposedText: string;
  target: string;
  status: string;
  createdAt: string;
  decidedAt: string | null;
  appliedProfileQaId: number | null;
  alsoSaveAsMilestone?: boolean;
  milestoneTitle?: string | null;
  milestoneTags?: string | null;
  appliedMilestoneId?: number | null;
}


export type StudyTopicStatus = 'NaoIniciado' | 'Estudando' | 'Atestado';

export interface StudyResource {
  id: number;
  title: string;
  url: string;
  sortOrder: number;
}

export interface StudyTopic {
  id: number;
  slug: string;
  title: string;
  gapDescription: string;
  prepTopic: string | null;
  status: StudyTopicStatus | string;
  sortOrder: number;
  resources: StudyResource[];
  questionsTotal: number;
  questionsAnswered: number;
  questionsEvaluated: number;
  progressPercent: number;
}

/** Auditoria determinística de PDF externo (spec 001, POST /api/ats-checker). */
export type AtsCheckerCheckStatus = 'pass' | 'warn' | 'fail';

export interface AtsCheckerCheck {
  code: string;
  status: AtsCheckerCheckStatus | string;
  /** true = inferência de layout, rotulada como heurística na UI. */
  heuristic: boolean;
  evidence: Record<string, number>;
  items: string[];
}

export interface AtsCheckerKeywordSummary {
  total: number;
  present: number;
  missing: string[];
}

export interface AtsCheckerReport {
  score: number;
  pageCount: number;
  wordCount: number;
  fileSizeBytes: number;
  jobId: number | null;
  keywords: AtsCheckerKeywordSummary | null;
  checks: AtsCheckerCheck[];
  generatedAt: string;
}

/** Carta de apresentação gerada por vaga (spec 002). Nada é enviado. */
export interface CoverLetterResponse {
  jobId: number;
  language: 'en' | 'pt' | string;
  coverLetter: string;
  removedUnevidencedTerms: string[];
  generatedAt: string;
}
