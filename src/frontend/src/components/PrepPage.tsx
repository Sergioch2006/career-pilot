import { useEffect, useState } from 'react';
import { Archive, CheckCircle2, Dumbbell, Import, Loader2, Plus, PlayCircle, Sparkles, TrendingUp, XCircle } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import {
  createPrepAttempt,
  createPrepQuestion,
  approvePrepPromotion,
  evaluatePrepAttempt,
  generatePrepQuestionsFromJob,
  getJobs,
  getPrepPromotions,
  getPrepQuestions,
  proposePrepPromotion,
  rejectPrepPromotion,
  importProfileQaToPrep,
  updatePrepQuestionStatus,
} from '../services/api';
import type { JobOfferResponse, PrepAttempt, PrepPromotion, PrepQuestion } from '../types/api';
import { formatLogTimestamp } from '../lib/format';
import { StudyPlanCard } from './StudyPlanCard';

interface RubricDimension { nota: number; justificativa?: string }
interface Rubric {
  dimensoes?: Record<string, RubricDimension>;
  pontos_fortes?: string[];
  melhorias?: string[];
  verificar?: string[];
  roteiro_sugerido?: string[];
}

function parseRubric(attempt: PrepAttempt): Rubric | null {
  if (!attempt.evaluationJson) return null;
  try {
    return JSON.parse(attempt.evaluationJson) as Rubric;
  } catch {
    return null;
  }
}

const DIMENSION_KEYS = ['fundamentacao', 'estrutura', 'especificidade', 'concisao'] as const;

/**
 * Módulo de preparação para entrevista (Fase 6.1). Isolado do fluxo
 * principal: praticar aqui não altera currículo, perfil, match nem ATS.
 */
export function PrepPage() {
  const { t, i18n } = useTranslation();
  const [questions, setQuestions] = useState<PrepQuestion[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [newQuestion, setNewQuestion] = useState('');
  const [newTopic, setNewTopic] = useState('');
  const [answerByQuestion, setAnswerByQuestion] = useState<Record<number, string>>({});
  const [busyId, setBusyId] = useState<number | null>(null);
  const [evaluatingId, setEvaluatingId] = useState<number | null>(null);
  const [promotions, setPromotions] = useState<PrepPromotion[]>([]);
  const [promotingAttemptId, setPromotingAttemptId] = useState<number | null>(null);
  const [promotionText, setPromotionText] = useState('');
  const [promotionAsMilestone, setPromotionAsMilestone] = useState(false);
  const [promotionMilestoneTitle, setPromotionMilestoneTitle] = useState('');
  const [promotionMilestoneTags, setPromotionMilestoneTags] = useState('');
  const [decidingId, setDecidingId] = useState<number | null>(null);
  const [jobs, setJobs] = useState<JobOfferResponse[]>([]);
  const [mockJobId, setMockJobId] = useState<number | null>(null);
  const [isGeneratingMock, setIsGeneratingMock] = useState(false);
  const [isImporting, setIsImporting] = useState(false);

  const load = async () => {
    setIsLoading(true);
    try {
      const [loadedQuestions, loadedPromotions, loadedJobs] = await Promise.all([
        getPrepQuestions(),
        getPrepPromotions(),
        getJobs(),
      ]);
      setQuestions(loadedQuestions);
      setPromotions(loadedPromotions);
      setJobs(loadedJobs);
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.loadFailed'));
    } finally {
      setIsLoading(false);
    }
  };

  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const replaceQuestion = (updated: PrepQuestion) =>
    setQuestions((prev) => prev.map((q) => (q.id === updated.id ? updated : q)));

  const handleCreate = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!newQuestion.trim()) return;
    setError(null);
    try {
      const created = await createPrepQuestion({
        question: newQuestion.trim(),
        topic: newTopic.trim() || undefined,
        language: i18n.language,
      });
      setQuestions((prev) => [created, ...prev]);
      setNewQuestion('');
      setNewTopic('');
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.saveFailed'));
    }
  };

  const handleImport = async () => {
    setIsImporting(true);
    setError(null);
    setNotice(null);
    try {
      const result = await importProfileQaToPrep();
      setNotice(t('prep.importedNotice', { imported: result.imported, skipped: result.skipped }));
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.importFailed'));
    } finally {
      setIsImporting(false);
    }
  };

  const handleAttempt = async (questionId: number) => {
    const answer = (answerByQuestion[questionId] ?? '').trim();
    if (!answer) return;
    setBusyId(questionId);
    setError(null);
    try {
      replaceQuestion(await createPrepAttempt(questionId, answer));
      setAnswerByQuestion((prev) => ({ ...prev, [questionId]: '' }));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.saveFailed'));
    } finally {
      setBusyId(null);
    }
  };

  const handleEvaluate = async (attemptId: number) => {
    setEvaluatingId(attemptId);
    setError(null);
    try {
      replaceQuestion(await evaluatePrepAttempt(attemptId));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.evaluateFailed'));
    } finally {
      setEvaluatingId(null);
    }
  };

  const handleProposePromotion = async (attemptId: number) => {
    if (!promotionText.trim()) return;
    setDecidingId(attemptId);
    setError(null);
    try {
      const created = await proposePrepPromotion(
        attemptId,
        promotionText.trim(),
        promotionAsMilestone
          ? { title: promotionMilestoneTitle.trim(), tags: promotionMilestoneTags.trim() }
          : null,
      );
      setPromotions((prev) => [created, ...prev]);
      setPromotingAttemptId(null);
      setPromotionText('');
      setPromotionAsMilestone(false);
      setNotice(t('prep.promotionProposedNotice'));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.promotionFailed'));
    } finally {
      setDecidingId(null);
    }
  };

  const handleDecidePromotion = async (promotionId: number, approve: boolean) => {
    setDecidingId(promotionId);
    setError(null);
    try {
      const decided = approve
        ? await approvePrepPromotion(promotionId)
        : await rejectPrepPromotion(promotionId);
      setPromotions((prev) => prev.map((p) => (p.id === decided.id ? decided : p)));
      setNotice(
        approve ? t('prep.promotionApprovedNotice') : t('prep.promotionRejectedNotice'),
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.promotionFailed'));
    } finally {
      setDecidingId(null);
    }
  };

  const handleGenerateMock = async () => {
    if (mockJobId === null) return;
    setIsGeneratingMock(true);
    setError(null);
    try {
      const created = await generatePrepQuestionsFromJob(mockJobId);
      setQuestions((prev) => [...created, ...prev]);
      setNotice(t('prep.mockGeneratedNotice', { count: created.length }));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.mockFailed'));
    } finally {
      setIsGeneratingMock(false);
    }
  };

  const mockQuestions =
    mockJobId === null ? [] : questions.filter((q) => q.jobOfferId === mockJobId);
  const mockAnswered = mockQuestions.filter((q) => q.attempts.length > 0).length;
  const mockEvaluatedAttempts = mockQuestions.flatMap((q) =>
    q.attempts.filter((a) => a.evaluationJson),
  );
  const mockAverage = (() => {
    const scores = mockEvaluatedAttempts.flatMap((attempt) => {
      const rubric = parseRubric(attempt);
      return DIMENSION_KEYS.map((key) => rubric?.dimensoes?.[key]?.nota).filter(
        (nota): nota is number => typeof nota === 'number',
      );
    });
    return scores.length === 0
      ? null
      : (scores.reduce((sum, nota) => sum + nota, 0) / scores.length).toFixed(1);
  })();
  const visibleQuestions = mockJobId === null ? questions : mockQuestions;

  const handleArchive = async (questionId: number) => {
    setBusyId(questionId);
    try {
      replaceQuestion(await updatePrepQuestionStatus(questionId, 'Arquivada'));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.errors.saveFailed'));
    } finally {
      setBusyId(null);
    }
  };

  return (
    <div className="space-y-6">
      <div className="glass-card rounded-2xl p-6 shadow-xl">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 className="flex items-center gap-2 text-lg font-semibold text-white">
              <Dumbbell className="h-5 w-5 text-lime-400" />
              {t('prep.title')}
            </h2>
            <p className="mt-1 text-sm text-slate-400">{t('prep.subtitle')}</p>
          </div>
          <button
            type="button"
            disabled={isImporting}
            onClick={() => void handleImport()}
            className="inline-flex items-center gap-2 rounded-full border border-white/15 bg-white/5 px-4 py-2 text-xs font-semibold text-white transition hover:bg-white/10 disabled:opacity-60"
          >
            {isImporting ? <Loader2 className="h-4 w-4 animate-spin" /> : <Import className="h-4 w-4" />}
            <span>{t('prep.importButton')}</span>
          </button>
        </div>

        <form onSubmit={(e) => void handleCreate(e)} className="mt-5 space-y-3">
          <div>
            <label htmlFor="prepQuestion" className="block text-xs font-medium text-slate-300">
              {t('prep.newQuestionLabel')}
            </label>
            <textarea
              id="prepQuestion"
              value={newQuestion}
              onChange={(e) => setNewQuestion(e.target.value)}
              rows={2}
              placeholder={t('prep.newQuestionPlaceholder')}
              className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
            />
          </div>
          <div className="flex flex-wrap items-end gap-3">
            <div className="min-w-48 flex-1">
              <label htmlFor="prepTopic" className="block text-xs font-medium text-slate-300">
                {t('prep.topicLabel')}
              </label>
              <input
                id="prepTopic"
                value={newTopic}
                onChange={(e) => setNewTopic(e.target.value)}
                placeholder={t('prep.topicPlaceholder')}
                className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
              />
            </div>
            <button
              type="submit"
              disabled={!newQuestion.trim()}
              className="inline-flex items-center gap-2 rounded-full bg-lime-400 px-5 py-2.5 text-sm font-bold text-slate-950 transition hover:bg-lime-300 disabled:opacity-60"
            >
              <Plus className="h-4 w-4" />
              <span>{t('prep.addButton')}</span>
            </button>
          </div>
        </form>

        {error && (
          <div role="alert" className="mt-4 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300">
            {error}
          </div>
        )}
        {notice && (
          <p role="status" aria-live="polite" className="mt-4 flex items-center gap-2 rounded-xl border border-lime-400/30 bg-lime-400/10 px-4 py-3 text-sm text-lime-300">
            <CheckCircle2 className="h-4 w-4 shrink-0 text-lime-400" />
            <span>{notice}</span>
          </p>
        )}
      </div>

      <StudyPlanCard />

      <div className="glass-card rounded-2xl p-6 shadow-xl">
        <h3 className="flex items-center gap-2 text-base font-semibold text-white">
          <PlayCircle className="h-5 w-5 text-violet-400" />
          {t('prep.mockTitle')}
        </h3>
        <p className="mt-1 text-sm text-slate-400">{t('prep.mockSubtitle')}</p>
        <div className="mt-4 flex flex-wrap items-end gap-3">
          <div className="min-w-64 flex-1">
            <label htmlFor="prepMockJob" className="block text-xs font-medium text-slate-300">
              {t('prep.mockJobLabel')}
            </label>
            <select
              id="prepMockJob"
              value={mockJobId ?? ''}
              onChange={(e) => setMockJobId(e.target.value ? Number(e.target.value) : null)}
              className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
            >
              <option value="">{t('prep.mockAllQuestions')}</option>
              {jobs.map((job) => (
                <option key={job.id} value={job.id}>
                  {job.title} — {job.company}
                </option>
              ))}
            </select>
          </div>
          <button
            type="button"
            disabled={mockJobId === null || isGeneratingMock}
            onClick={() => void handleGenerateMock()}
            className="inline-flex items-center gap-2 rounded-full bg-violet-600 px-5 py-2.5 text-sm font-semibold text-white transition hover:bg-violet-500 disabled:opacity-60"
          >
            {isGeneratingMock ? (
              <Loader2 className="h-4 w-4 animate-spin" />
            ) : (
              <Sparkles className="h-4 w-4" />
            )}
            <span>
              {isGeneratingMock ? t('prep.mockGeneratingButton') : t('prep.mockGenerateButton')}
            </span>
          </button>
        </div>
        {mockJobId !== null && (
          <p role="status" className="mt-4 text-sm text-slate-300">
            {t('prep.mockSummary', {
              total: mockQuestions.length,
              answered: mockAnswered,
              evaluated: mockEvaluatedAttempts.length,
              average: mockAverage ?? '—',
            })}
          </p>
        )}
      </div>

      {promotions.length > 0 && (
        <div className="glass-card rounded-2xl p-6 shadow-xl">
          <h3 className="flex items-center gap-2 text-base font-semibold text-white">
            <TrendingUp className="h-5 w-5 text-lime-400" />
            {t('prep.promotionsTitle')}
          </h3>
          <p className="mt-1 text-sm text-slate-400">{t('prep.promotionsSubtitle')}</p>
          <div className="mt-4 space-y-3">
            {promotions.map((promotion) => (
              <div key={promotion.id} className="rounded-xl border border-white/10 bg-white/5 px-4 py-3">
                <div className="flex flex-wrap items-start justify-between gap-2">
                  <p className="text-sm font-semibold text-white">{promotion.question}</p>
                  <span className="rounded-full bg-white/5 px-2.5 py-0.5 text-[10px] font-semibold text-slate-300">
                    {t(`prep.promotionStatus.${promotion.status}`, {
                      defaultValue: promotion.status,
                    })}
                  </span>
                </div>
                <p className="mt-1 whitespace-pre-wrap text-sm text-slate-200">
                  {promotion.proposedText}
                </p>
                {promotion.alsoSaveAsMilestone && (
                  <p className="mt-1 text-[11px] text-lime-300">
                    {promotion.appliedMilestoneId
                      ? t('prep.promotionMilestoneSaved')
                      : t('prep.promotionMilestonePending')}
                    {promotion.milestoneTitle ? ` · ${promotion.milestoneTitle}` : ''}
                  </p>
                )}
                {promotion.status === 'Proposta' && (
                  <div className="mt-3 flex justify-end gap-2">
                    <button
                      type="button"
                      disabled={decidingId === promotion.id}
                      onClick={() => void handleDecidePromotion(promotion.id, false)}
                      className="inline-flex items-center gap-2 rounded-full border border-red-500/40 bg-red-500/10 px-4 py-1.5 text-xs font-semibold text-red-300 transition hover:bg-red-500/20 disabled:opacity-60"
                    >
                      <XCircle className="h-3.5 w-3.5" />
                      <span>{t('prep.promotionRejectButton')}</span>
                    </button>
                    <button
                      type="button"
                      disabled={decidingId === promotion.id}
                      onClick={() => void handleDecidePromotion(promotion.id, true)}
                      className="inline-flex items-center gap-2 rounded-full bg-lime-400 px-4 py-1.5 text-xs font-bold text-slate-950 transition hover:bg-lime-300 disabled:opacity-60"
                    >
                      {decidingId === promotion.id ? (
                        <Loader2 className="h-3.5 w-3.5 animate-spin" />
                      ) : (
                        <CheckCircle2 className="h-3.5 w-3.5" />
                      )}
                      <span>{t('prep.promotionApproveButton')}</span>
                    </button>
                  </div>
                )}
              </div>
            ))}
          </div>
        </div>
      )}

      {isLoading ? (
        <div role="status" className="glass-card flex items-center justify-center gap-2 rounded-2xl py-10 text-sm text-slate-400">
          <Loader2 className="h-4 w-4 animate-spin text-violet-400" />
          <span>{t('prep.loading')}</span>
        </div>
      ) : visibleQuestions.length === 0 ? (
        <div className="glass-card rounded-2xl py-10 text-center text-sm text-slate-400">
          {t('prep.emptyState')}
        </div>
      ) : (
        <div className="space-y-4">
          {visibleQuestions.map((question) => (
            <article key={question.id} className="glass-card rounded-2xl p-6 shadow-xl">
              <div className="flex flex-wrap items-start justify-between gap-3">
                <div>
                  <h3 className="text-base font-semibold text-white">{question.question}</h3>
                  <p className="mt-1 text-[11px] text-slate-400">
                    {[question.topic, question.jobTitle, question.gapTopic, t(`prep.source.${question.source}`, { defaultValue: question.source })]
                      .filter(Boolean)
                      .join(' · ')}
                  </p>
                </div>
                <div className="flex items-center gap-2">
                  <span className="rounded-full bg-white/5 px-2.5 py-0.5 text-[10px] font-semibold text-slate-300">
                    {t(`prep.status.${question.status}`, { defaultValue: question.status })}
                  </span>
                  {question.status !== 'Arquivada' && (
                    <button
                      type="button"
                      disabled={busyId === question.id}
                      onClick={() => void handleArchive(question.id)}
                      aria-label={t('prep.archiveButton')}
                      className="inline-flex items-center gap-1 rounded-full border border-white/10 bg-white/5 px-2.5 py-1 text-[11px] text-slate-300 transition hover:bg-white/10 disabled:opacity-60"
                    >
                      <Archive className="h-3.5 w-3.5" />
                      <span>{t('prep.archiveButton')}</span>
                    </button>
                  )}
                </div>
              </div>

              {question.attempts.length > 0 && (
                <div className="mt-4 space-y-3">
                  {question.attempts.map((attempt, index) => (
                    <div key={attempt.id} className="rounded-xl border border-white/10 bg-white/5 px-4 py-3">
                      <p className="text-[11px] font-semibold text-slate-400">
                        {t('prep.attemptLabel', {
                          number: index + 1,
                          when: formatLogTimestamp(attempt.submittedAt, i18n.language),
                        })}
                      </p>
                      <p className="mt-1 whitespace-pre-wrap text-sm text-slate-200">{attempt.answer}</p>
                      {(() => {
                        const rubric = parseRubric(attempt);
                        if (!rubric) {
                          return (
                            <div className="mt-3 flex justify-end">
                              <button
                                type="button"
                                disabled={evaluatingId === attempt.id}
                                onClick={() => void handleEvaluate(attempt.id)}
                                className="inline-flex items-center gap-2 rounded-full border border-lime-400/40 bg-lime-400/10 px-4 py-1.5 text-xs font-semibold text-lime-300 transition hover:bg-lime-400/20 disabled:opacity-60"
                              >
                                {evaluatingId === attempt.id ? (
                                  <Loader2 className="h-3.5 w-3.5 animate-spin" />
                                ) : (
                                  <Sparkles className="h-3.5 w-3.5" />
                                )}
                                <span>
                                  {evaluatingId === attempt.id
                                    ? t('prep.evaluatingButton')
                                    : t('prep.evaluateButton')}
                                </span>
                              </button>
                            </div>
                          );
                        }
                        return (
                          <div className="mt-3 space-y-3 border-t border-white/10 pt-3">
                            <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
                              {DIMENSION_KEYS.map((key) => {
                                const dimension = rubric.dimensoes?.[key];
                                return (
                                  <div key={key} className="rounded-xl bg-[#0b0b12] px-3 py-2">
                                    <p className="text-[10px] font-semibold uppercase tracking-wide text-slate-400">
                                      {t(`prep.rubric.${key}`)}
                                    </p>
                                    <p className="text-lg font-bold text-lime-400">
                                      {dimension?.nota ?? '—'}
                                      <span className="text-xs text-slate-500">/5</span>
                                    </p>
                                    {dimension?.justificativa && (
                                      <p className="mt-0.5 text-[11px] text-slate-400">
                                        {dimension.justificativa}
                                      </p>
                                    )}
                                  </div>
                                );
                              })}
                            </div>
                            {(
                              [
                                ['pontos_fortes', rubric.pontos_fortes],
                                ['melhorias', rubric.melhorias],
                                ['verificar', rubric.verificar],
                                ['roteiro_sugerido', rubric.roteiro_sugerido],
                              ] as const
                            )
                              .filter(([, items]) => items && items.length > 0)
                              .map(([key, items]) => (
                                <div key={key}>
                                  <p className="text-[11px] font-semibold uppercase tracking-wide text-slate-400">
                                    {t(`prep.rubric.${key}`)}
                                  </p>
                                  <ul className="mt-1 list-disc space-y-0.5 pl-5 text-sm text-slate-200">
                                    {items!.map((item) => (
                                      <li key={item}>{item}</li>
                                    ))}
                                  </ul>
                                </div>
                              ))}
                            {attempt.evaluationModel && (
                              <p className="text-[10px] text-slate-500">
                                {t('prep.evaluatedBy', {
                                  provider: attempt.evaluationProvider ?? '',
                                  model: attempt.evaluationModel,
                                })}
                              </p>
                            )}
                          </div>
                        );
                      })()}
                      {promotingAttemptId === attempt.id ? (
                        <div className="mt-3 border-t border-white/10 pt-3">
                          <label
                            htmlFor={`prep-promotion-${attempt.id}`}
                            className="block text-xs font-medium text-slate-300"
                          >
                            {t('prep.promotionTextLabel')}
                          </label>
                          <textarea
                            id={`prep-promotion-${attempt.id}`}
                            value={promotionText}
                            onChange={(e) => setPromotionText(e.target.value)}
                            rows={3}
                            className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white focus:border-lime-400 focus:outline-none focus:ring-2 focus:ring-lime-400/30"
                          />
                          <p className="mt-1 text-[11px] text-slate-400">
                            {t('prep.promotionHint')}
                          </p>
                          <label className="mt-3 flex cursor-pointer items-start gap-2.5 text-xs text-slate-300">
                            <input
                              type="checkbox"
                              checked={promotionAsMilestone}
                              onChange={(e) => setPromotionAsMilestone(e.target.checked)}
                              className="mt-0.5 h-4 w-4 rounded accent-lime-400"
                            />
                            <span>
                              {t('prep.promotionAsMilestoneLabel')}
                              <span className="block text-[11px] text-slate-500">
                                {t('prep.promotionAsMilestoneHint')}
                              </span>
                            </span>
                          </label>
                          {promotionAsMilestone && (
                            <div className="mt-2 grid grid-cols-1 gap-2 sm:grid-cols-2">
                              <input
                                type="text"
                                value={promotionMilestoneTitle}
                                onChange={(e) => setPromotionMilestoneTitle(e.target.value)}
                                placeholder={t('prep.promotionMilestoneTitlePlaceholder')}
                                aria-label={t('prep.promotionMilestoneTitlePlaceholder')}
                                className="rounded-lg border border-white/10 bg-[#0b0b12] px-3 py-2 text-xs text-white placeholder:text-slate-500 focus:border-lime-400 focus:outline-none"
                              />
                              <input
                                type="text"
                                value={promotionMilestoneTags}
                                onChange={(e) => setPromotionMilestoneTags(e.target.value)}
                                placeholder={t('prep.promotionMilestoneTagsPlaceholder')}
                                aria-label={t('prep.promotionMilestoneTagsPlaceholder')}
                                className="rounded-lg border border-white/10 bg-[#0b0b12] px-3 py-2 text-xs text-white placeholder:text-slate-500 focus:border-lime-400 focus:outline-none"
                              />
                            </div>
                          )}
                          <div className="mt-2 flex justify-end gap-2">
                            <button
                              type="button"
                              onClick={() => setPromotingAttemptId(null)}
                              className="rounded-full border border-white/15 bg-white/5 px-4 py-1.5 text-xs font-semibold text-white transition hover:bg-white/10"
                            >
                              {t('prep.promotionCancelButton')}
                            </button>
                            <button
                              type="button"
                              disabled={decidingId === attempt.id || !promotionText.trim()}
                              onClick={() => void handleProposePromotion(attempt.id)}
                              className="inline-flex items-center gap-2 rounded-full bg-lime-400 px-4 py-1.5 text-xs font-bold text-slate-950 transition hover:bg-lime-300 disabled:opacity-60"
                            >
                              {decidingId === attempt.id && (
                                <Loader2 className="h-3.5 w-3.5 animate-spin" />
                              )}
                              <span>{t('prep.promotionProposeButton')}</span>
                            </button>
                          </div>
                        </div>
                      ) : (
                        <div className="mt-3 flex justify-end">
                          <button
                            type="button"
                            onClick={() => {
                              setPromotingAttemptId(attempt.id);
                              setPromotionText(attempt.answer);
                              setPromotionAsMilestone(false);
                              setPromotionMilestoneTitle(question.gapTopic ?? question.topic ?? '');
                              setPromotionMilestoneTags(
                                [question.gapTopic, question.topic].filter(Boolean).join(', '),
                              );
                            }}
                            className="inline-flex items-center gap-2 rounded-full border border-white/15 bg-white/5 px-4 py-1.5 text-xs font-semibold text-white transition hover:bg-white/10"
                          >
                            <TrendingUp className="h-3.5 w-3.5 text-lime-400" />
                            <span>{t('prep.promoteButton')}</span>
                          </button>
                        </div>
                      )}
                    </div>
                  ))}
                </div>
              )}

              {question.status !== 'Arquivada' && (
                <div className="mt-4">
                  <label htmlFor={`prep-answer-${question.id}`} className="block text-xs font-medium text-slate-300">
                    {question.attempts.length === 0 ? t('prep.answerLabel') : t('prep.newAttemptLabel')}
                  </label>
                  <textarea
                    id={`prep-answer-${question.id}`}
                    value={answerByQuestion[question.id] ?? ''}
                    onChange={(e) =>
                      setAnswerByQuestion((prev) => ({ ...prev, [question.id]: e.target.value }))
                    }
                    rows={4}
                    placeholder={t('prep.answerPlaceholder')}
                    className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
                  />
                  <div className="mt-2 flex justify-end">
                    <button
                      type="button"
                      disabled={busyId === question.id || !(answerByQuestion[question.id] ?? '').trim()}
                      onClick={() => void handleAttempt(question.id)}
                      className="inline-flex items-center gap-2 rounded-full bg-violet-600 px-5 py-2 text-sm font-semibold text-white transition hover:bg-violet-500 disabled:opacity-60"
                    >
                      {busyId === question.id && <Loader2 className="h-4 w-4 animate-spin" />}
                      <span>{t('prep.saveAttemptButton')}</span>
                    </button>
                  </div>
                </div>
              )}
            </article>
          ))}
        </div>
      )}
    </div>
  );
}
