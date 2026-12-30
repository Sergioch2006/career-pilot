import i18n from '../i18n';
import type {
  AtsCheckerReport,
  AtsResumePreviewResponse,
  CoverLetterResponse,
  JobOfferResponse,
  ProfileQaItem,
  ProfileResponse,
  PrepPromotion,
  PrepQuestion,
  StudyTopic,
  StudyTopicStatus,
  ProjectMilestoneItem,
  TelemetryLogsResponse,
} from '../types/api';

function apiFetch(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
  const headers = new Headers(init?.headers);
  headers.set('Accept-Language', i18n.language || 'pt-BR');
  // Body string e sempre JSON aqui: sem Content-Type o ASP.NET responde 415
  // e a mudanca se perde em silencio (bug do funil, 28/12/2026).
  if (typeof init?.body === 'string' && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }
  return fetch(input, { ...init, headers });
}

async function parseErrorMessage(response: Response): Promise<string> {
  try {
    const data = (await response.json()) as { error?: string; message?: string };
    return data.error || data.message || `HTTP ${response.status}`;
  } catch {
    return `HTTP ${response.status}`;
  }
}

/** Erro de API com `code` estável do backend, para a UI traduzir (i18n). */
export class ApiError extends Error {
  readonly code?: string;
  readonly status: number;

  constructor(message: string, status: number, code?: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
  }
}

async function parseApiError(response: Response): Promise<ApiError> {
  try {
    const data = (await response.json()) as {
      error?: string;
      message?: string;
      code?: string;
    };
    return new ApiError(
      data.error || data.message || `HTTP ${response.status}`,
      response.status,
      data.code,
    );
  } catch {
    return new ApiError(`HTTP ${response.status}`, response.status);
  }
}

export async function getLatestProfile(): Promise<ProfileResponse | null> {
  const response = await apiFetch('/api/profiles/latest');
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileResponse;
}

export async function getProfiles(): Promise<ProfileResponse[]> {
  const response = await apiFetch('/api/profiles');
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileResponse[];
}

export async function updateProfileText(
  id: number,
  payload: { text: string; fullName?: string; email?: string }
): Promise<ProfileResponse> {
  const response = await apiFetch(`/api/profiles/${id}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileResponse;
}

export async function updateProfileFile(
  id: number,
  file: File,
  fullName?: string,
  email?: string
): Promise<ProfileResponse> {
  const formData = new FormData();
  formData.append('file', file);
  if (fullName?.trim()) formData.append('fullName', fullName.trim());
  if (email?.trim()) formData.append('email', email.trim());

  const response = await apiFetch(`/api/profiles/${id}`, {
    method: 'PUT',
    body: formData,
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileResponse;
}

export async function setActiveProfile(id: number): Promise<ProfileResponse> {
  const response = await apiFetch(`/api/profiles/${id}/active`, {
    method: 'PUT',
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileResponse;
}

export async function deleteProfile(id: number): Promise<void> {
  const response = await apiFetch(`/api/profiles/${id}`, {
    method: 'DELETE',
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
}

export async function importProfileText(payload: {
  text: string;
  fullName?: string;
  email?: string;
}): Promise<ProfileResponse> {
  const response = await apiFetch('/api/profiles/import', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileResponse;
}

export async function importProfileFile(
  file: File,
  fullName?: string,
  email?: string
): Promise<ProfileResponse> {
  const formData = new FormData();
  formData.append('file', file);
  if (fullName?.trim()) {
    formData.append('fullName', fullName.trim());
  }
  if (email?.trim()) {
    formData.append('email', email.trim());
  }

  const response = await apiFetch('/api/profiles/import', {
    method: 'POST',
    body: formData,
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileResponse;
}

export async function getProfileQAs(profileId?: number): Promise<ProfileQaItem[]> {
  const query = profileId ? `?profileId=${profileId}` : '';
  const response = await apiFetch(`/api/profile/qa${query}`);
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileQaItem[];
}

export async function generateInterviewQuestions(): Promise<ProfileQaItem[]> {
  const response = await apiFetch('/api/profile/interview/generate', {
    method: 'POST',
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileQaItem[];
}


export async function createProfileQa(payload: {
  userProfileId?: number;
  question: string;
  answer?: string;
  category?: string;
}): Promise<ProfileQaItem> {
  const response = await apiFetch('/api/profile/qa', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileQaItem;
}

export async function saveProfileQaAnswer(id: number, answer: string): Promise<ProfileQaItem> {
  const response = await apiFetch(`/api/profile/qa/${id}/answer`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ answer }),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProfileQaItem;
}

export async function getJobs(): Promise<JobOfferResponse[]> {
  const response = await apiFetch('/api/jobs');
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as JobOfferResponse[];
}

export async function analyzeJobOffer(payload: {
  title?: string;
  company?: string;
  url?: string;
  description?: string;
}): Promise<JobOfferResponse> {
  const response = await apiFetch('/api/jobs/analyze', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as JobOfferResponse;
}

export async function downloadJobInterviewPdf(jobId: number): Promise<void> {
  const response = await apiFetch(`/api/jobs/${jobId}/pdf`);
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }

  const blob = await response.blob();
  const disposition = response.headers.get('content-disposition');
  const match = disposition?.match(/filename\*?=(?:UTF-8'')?"?([^";]+)"?/i);
  const fileName = match?.[1] ? decodeURIComponent(match[1]) : `Guia_Entrevista_Vaga_${jobId}.pdf`;

  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

export async function updatePipelineStatus(
  jobId: number,
  status: string,
  note?: string,
): Promise<JobOfferResponse> {
  const response = await apiFetch(`/api/jobs/${jobId}/pipeline-status`, {
    method: 'PATCH',
    body: JSON.stringify({ status, note }),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as JobOfferResponse;
}
export async function generateRecruiterReply(jobId: number): Promise<JobOfferResponse> {
  const response = await apiFetch(`/api/jobs/${jobId}/reply`, {
    method: 'POST',
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as JobOfferResponse;
}

export async function downloadAtsResumePdf(jobId: number): Promise<string> {
  const response = await apiFetch(`/api/jobs/${jobId}/resume/pdf`);
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }

  const blob = await response.blob();
  const disposition = response.headers.get('content-disposition');
  const match = disposition?.match(/filename\*?=(?:UTF-8'')?"?([^";]+)"?/i);
  const fileName = match?.[1] ? decodeURIComponent(match[1]) : `Resume_ATS_${jobId}.pdf`;

  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);

  return fileName;
}

export async function getTelemetryLogs(): Promise<TelemetryLogsResponse> {
  const response = await apiFetch('/api/telemetry/logs?take=10');
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as TelemetryLogsResponse;
}

export async function getMilestones(): Promise<ProjectMilestoneItem[]> {
  const response = await apiFetch('/api/milestones');
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProjectMilestoneItem[];
}

export async function createMilestone(payload: {
  title: string;
  description: string;
  category?: string;
  tags?: string;
}): Promise<ProjectMilestoneItem> {
  const response = await apiFetch('/api/milestones', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as ProjectMilestoneItem;
}

export async function generateCustomAtsPreview(
  jobId: number,
  milestoneIds: number[],
  forceRegenerate = false
): Promise<AtsResumePreviewResponse> {
  const response = await apiFetch(`/api/jobs/${jobId}/ats-resume`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ milestoneIds, format: 'preview', forceRegenerate }),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }
  return (await response.json()) as AtsResumePreviewResponse;
}

export async function downloadCustomAtsResume(
  jobId: number,
  milestoneIds: number[],
  format: 'pdf' | 'docx'
): Promise<string> {
  const response = await apiFetch(`/api/jobs/${jobId}/ats-resume`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ milestoneIds, format }),
  });
  if (!response.ok) {
    throw new Error(await parseErrorMessage(response));
  }

  const blob = await response.blob();
  const disposition = response.headers.get('content-disposition');
  const match = disposition?.match(/filename\*?=(?:UTF-8'')?"?([^";]+)"?/i);
  const fileName = match?.[1] ? decodeURIComponent(match[1]) : `Resume_ATS_${jobId}.${format}`;

  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);

  return fileName;
}

export async function getPrepQuestions(): Promise<PrepQuestion[]> {
  const response = await apiFetch('/api/prep/questions');
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepQuestion[];
}

export async function createPrepQuestion(payload: {
  question: string;
  topic?: string;
  language?: string;
}): Promise<PrepQuestion> {
  const response = await apiFetch('/api/prep/questions', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepQuestion;
}

export async function updatePrepQuestionStatus(
  id: number,
  status: string,
): Promise<PrepQuestion> {
  const response = await apiFetch(`/api/prep/questions/${id}`, {
    method: 'PATCH',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ status }),
  });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepQuestion;
}

export async function createPrepAttempt(
  questionId: number,
  answer: string,
): Promise<PrepQuestion> {
  const response = await apiFetch(`/api/prep/questions/${questionId}/attempts`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ answer }),
  });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepQuestion;
}

export async function importProfileQaToPrep(): Promise<{ imported: number; skipped: number }> {
  const response = await apiFetch('/api/prep/import-profile-qa', { method: 'POST' });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as { imported: number; skipped: number };
}


export async function evaluatePrepAttempt(attemptId: number): Promise<PrepQuestion> {
  const response = await apiFetch(`/api/prep/attempts/${attemptId}/evaluate`, {
    method: 'POST',
  });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepQuestion;
}


export async function proposePrepPromotion(
  attemptId: number,
  proposedText: string,
  milestone?: { title: string; tags: string } | null,
): Promise<PrepPromotion> {
  const response = await apiFetch(`/api/prep/attempts/${attemptId}/promote`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      proposedText,
      alsoSaveAsMilestone: Boolean(milestone),
      milestoneTitle: milestone?.title || null,
      milestoneTags: milestone?.tags || null,
    }),
  });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepPromotion;
}

export async function getPrepPromotions(): Promise<PrepPromotion[]> {
  const response = await apiFetch('/api/prep/promotions');
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepPromotion[];
}

export async function approvePrepPromotion(id: number): Promise<PrepPromotion> {
  const response = await apiFetch(`/api/prep/promotions/${id}/approve`, { method: 'POST' });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepPromotion;
}

export async function rejectPrepPromotion(id: number): Promise<PrepPromotion> {
  const response = await apiFetch(`/api/prep/promotions/${id}/reject`, { method: 'POST' });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepPromotion;
}


export async function generatePrepQuestionsFromJob(jobId: number): Promise<PrepQuestion[]> {
  const response = await apiFetch(`/api/prep/questions/from-job/${jobId}`, {
    method: 'POST',
  });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as PrepQuestion[];
}


export async function getStudyPlan(): Promise<StudyTopic[]> {
  const response = await apiFetch('/api/prep/study-plan');
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as StudyTopic[];
}

export async function updateStudyTopicStatus(
  id: number,
  status: StudyTopicStatus,
): Promise<StudyTopic> {
  const response = await apiFetch(`/api/prep/study-plan/${id}`, {
    method: 'PATCH',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ status }),
  });
  if (!response.ok) throw new Error(await parseErrorMessage(response));
  return (await response.json()) as StudyTopic;
}

/**
 * Auditoria determinística de PDF externo (spec 001). O arquivo vai só
 * nesta requisição: o backend audita em memória e nada é persistido.
 * `jobId` opcional liga o check de keywords contra a vaga.
 */
export async function auditAtsPdf(
  file: File,
  jobId?: number | null,
): Promise<AtsCheckerReport> {
  const formData = new FormData();
  formData.append('file', file);
  if (jobId != null) {
    formData.append('jobId', String(jobId));
  }
  const response = await apiFetch('/api/ats-checker', {
    method: 'POST',
    body: formData,
  });
  if (!response.ok) {
    throw await parseApiError(response);
  }
  return (await response.json()) as AtsCheckerReport;
}

/**
 * Gera (ou regera) a carta de apresentação da vaga (spec 002). O texto
 * volta editável e fica persistido em `fitAnalysis.carta_apresentacao`;
 * nada é enviado para fora — quem envia é o usuário.
 */
export async function generateCoverLetter(jobId: number): Promise<CoverLetterResponse> {
  const response = await apiFetch(`/api/jobs/${jobId}/cover-letter`, {
    method: 'POST',
  });
  if (!response.ok) {
    throw await parseApiError(response);
  }
  return (await response.json()) as CoverLetterResponse;
}
