import { Briefcase, CheckCircle2, Eye, FileCheck2, FileDown, Loader2, Plus, Sparkles } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { PIPELINE_STATUSES, rankMilestonesForJob, safePublicUrl } from '../lib/jobs';
import { formatLogTimestamp } from '../lib/format';
import type {
  AtsResumePreviewResponse,
  JobOfferResponse,
  ProjectMilestoneItem,
} from '../types/api';

export type JobCardTab = 'analysis' | 'ats';

export interface JobCardProps {
  job: JobOfferResponse;
  tab: JobCardTab;
  notice?: string;
  isDownloadingGuide: boolean;
  isGeneratingGapQuestions: boolean;
  isAtsBusy: boolean;
  preview: AtsResumePreviewResponse | null | undefined;
  milestones: ProjectMilestoneItem[];
  selectedMilestoneIds: number[];
  newMilestoneTitle: string;
  newMilestoneDesc: string;
  newMilestoneTags: string;
  isAddingMilestone: boolean;
  onTabChange: (jobId: number, tab: JobCardTab) => void;
  onPipelineStatusChange: (jobId: number, status: string) => void;
  onDownloadGuidePdf: (jobId: number) => void;
  onGenerateGapQuestions: (jobId: number) => void;
  onPreviewAts: (jobId: number, forceRegenerate?: boolean) => void;
  onDownloadAts: (jobId: number, format: 'pdf' | 'docx') => void;
  onToggleMilestone: (jobId: number, milestoneId: number) => void;
  onNewMilestoneTitleChange: (value: string) => void;
  onNewMilestoneDescChange: (value: string) => void;
  onNewMilestoneTagsChange: (value: string) => void;
  onAddMilestone: (event: React.FormEvent) => void;
}

function MatchRing({ score, label }: { score: number; label: string }) {
  const clamped = Math.max(0, Math.min(100, score));
  const radius = 34;
  const circumference = 2 * Math.PI * radius;
  const offset = circumference - (clamped / 100) * circumference;

  return (
    <div className="relative flex h-24 w-24 shrink-0 items-center justify-center">
      <svg className="h-24 w-24 -rotate-90" viewBox="0 0 84 84">
        <circle cx="42" cy="42" r={radius} stroke="rgba(255,255,255,0.1)" strokeWidth="7" fill="none" />
        <circle
          cx="42"
          cy="42"
          r={radius}
          stroke="#8b5cf6"
          strokeWidth="7"
          strokeLinecap="round"
          strokeDasharray={circumference}
          strokeDashoffset={offset}
          fill="none"
        />
      </svg>
      <div className="absolute flex flex-col items-center text-center">
        <span className="text-lg font-bold text-lime-400">{clamped}%</span>
        <span className="text-[9px] font-semibold tracking-widest text-slate-400">{label}</span>
      </div>
    </div>
  );
}

/**
 * Card de uma vaga (extraído da JobOffersPage na Fase 5+). Componente
 * controlado: estado e efeitos ficam na página, aqui só apresentação e
 * callbacks — o que permite testar o card isolado.
 */
export function JobCard(props: JobCardProps) {
  const { t, i18n } = useTranslation();
  const {
    job,
    tab,
    notice,
    isDownloadingGuide,
    isGeneratingGapQuestions,
    isAtsBusy,
    preview,
    milestones,
    selectedMilestoneIds: selectedIds,
    newMilestoneTitle,
    newMilestoneDesc,
    newMilestoneTags,
    isAddingMilestone,
    onTabChange,
    onPipelineStatusChange,
    onDownloadGuidePdf,
    onGenerateGapQuestions,
    onPreviewAts,
    onDownloadAts,
    onToggleMilestone,
    onNewMilestoneTitleChange,
    onNewMilestoneDescChange,
    onNewMilestoneTagsChange,
    onAddMilestone,
  } = props;
  const gaps = job.fitAnalysis?.gaps_e_estudos ?? [];
  const rankedMilestones = rankMilestonesForJob(milestones, job);
  const relevantMilestones = rankedMilestones.filter((r) => r.score > 0);
  const otherMilestones = rankedMilestones.filter((r) => r.score === 0);
  const gapsWithoutMilestone = gaps.filter(
    (gap) => !relevantMilestones.some((r) => r.matchedGaps.includes(gap.topico)),
  );
  const strengths = job.fitAnalysis?.pontos_fortes ?? [];

  return (
      <div className="glass-card rounded-2xl p-6 shadow-xl">
        <div className="flex flex-col gap-5 sm:flex-row sm:items-center sm:justify-between">
          <div className="flex items-center gap-4">
            {job.fitScore !== null ? (
              <MatchRing score={job.fitScore} label={t('jobs.matchLabel')} />
            ) : (
              <div className="flex h-14 w-14 shrink-0 items-center justify-center rounded-2xl bg-violet-600/20 text-violet-300">
                <Briefcase className="h-6 w-6" />
              </div>
            )}
            <div>
              <div className="flex flex-wrap items-center gap-2">
                <h4 className="text-lg font-bold text-white">{job.title}</h4>
                <span
                  className={`inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-[10px] font-semibold ${
                    job.analysisStatus === 'Reanalyzing'
                      ? 'bg-amber-500/20 text-amber-300'
                      : job.analysisStatus === 'Error'
                        ? 'bg-red-500/20 text-red-300'
                        : 'bg-lime-400/15 text-lime-300'
                  }`}
                >
                  {job.analysisStatus === 'Reanalyzing' && <Loader2 className="h-3 w-3 animate-spin" />}
                  <span>
                    {t(`jobs.status.${job.analysisStatus}`, { defaultValue: job.analysisStatus })}
                  </span>
                </span>
              </div>
              <p className="text-sm text-violet-300">{job.company}</p>
              {job.userProfileName && (
                <p className="mt-0.5 text-[11px] text-slate-400">
                  {t('jobs.jobProfile', { name: job.userProfileName })}
                </p>
              )}
              {(job.sourceMailbox || job.sourcePlatform || job.sourceSubject) && (
                <p className="mt-0.5 text-[11px] text-slate-400">
                  {t('jobs.origin', {
                    origin: [
                      job.sourceMailbox,
                      job.sourcePlatform,
                      job.sourceMessageDate
                        ? new Date(job.sourceMessageDate).toLocaleDateString()
                        : null,
                      job.sourceSubject,
                    ]
                      .filter(Boolean)
                      .join(' · '),
                  })}
                </p>
              )}
              {safePublicUrl(job.url) && (
                <p className="mt-0.5 text-[11px]">
                  <a
                    href={safePublicUrl(job.url)!}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="text-violet-300 underline decoration-violet-300/40 underline-offset-2 hover:text-violet-200 focus:outline-none focus:ring-2 focus:ring-violet-500 rounded"
                  >
                    {t('jobs.openPosting')}
                  </a>
                </p>
              )}
              <div className="mt-1.5 flex flex-wrap items-center gap-1.5 text-[11px]">
                {[job.workModel, job.seniorityLevel, job.contractType, job.triageVerdict]
                  .filter(Boolean)
                  .map((chip) => (
                    <span
                      key={chip}
                      className="rounded-full border border-white/10 bg-white/5 px-2 py-0.5 text-slate-300"
                    >
                      {chip}
                    </span>
                  ))}
                <label className="inline-flex items-center gap-1 text-slate-400">
                  <span>{t('jobs.pipelineLabel')}</span>
                  <select
                    aria-label={t('jobs.pipelineLabel')}
                    value={job.pipelineStatus ?? 'Nova'}
                    onChange={(e) => void onPipelineStatusChange(job.id, e.target.value)}
                    className="rounded-full border border-white/10 bg-[#0b0b12] px-2 py-0.5 text-[11px] text-slate-200 focus:border-violet-500 focus:outline-none"
                  >
                    {PIPELINE_STATUSES.map((status) => (
                      <option key={status} value={status}>
                        {t(`jobs.pipeline.${status}`, { defaultValue: status })}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
              <div role="tablist" aria-label={job.title} className="mt-2 flex flex-wrap gap-2 text-[11px] text-slate-300">
                <button
                  type="button"
                  role="tab"
                  aria-selected={tab === 'analysis'}
                  onClick={() => onTabChange(job.id, 'analysis')}
                  className={`rounded-full px-3 py-1 font-medium transition ${
                    tab === 'analysis'
                      ? 'bg-violet-600 text-white'
                      : 'border border-white/10 bg-white/5 text-slate-300 hover:bg-white/10'
                  }`}
                >
                  {t('jobs.tabAnalysis')}
                </button>
                <button
                  type="button"
                  role="tab"
                  aria-selected={tab === 'ats'}
                  onClick={() => onTabChange(job.id, 'ats')}
                  className={`inline-flex items-center gap-1 rounded-full px-3 py-1 font-medium transition ${
                    tab === 'ats'
                      ? 'bg-lime-400 font-bold text-slate-950'
                      : 'border border-white/10 bg-white/5 text-slate-300 hover:bg-white/10'
                  }`}
                >
                  <FileCheck2 className="h-3.5 w-3.5" />
                  <span>{t('jobs.tabAts')}</span>
                </button>
              </div>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2.5">
            <button
              type="button"
              disabled={isDownloadingGuide}
              onClick={() => void onDownloadGuidePdf(job.id)}
              className="inline-flex items-center gap-2 rounded-full border border-white/15 bg-white/5 px-4 py-2 text-xs font-semibold text-white transition hover:bg-white/10 disabled:opacity-60"
            >
              {isDownloadingGuide ? (
                <Loader2 className="h-4 w-4 animate-spin" />
              ) : (
                <FileDown className="h-4 w-4 text-violet-400" />
              )}
              <span>{isDownloadingGuide ? t('jobs.generatingGuidePdf') : t('jobs.downloadGuidePdf')}</span>
            </button>
            <button
              type="button"
              disabled={isGeneratingGapQuestions}
              onClick={() => onGenerateGapQuestions(job.id)}
              className="inline-flex items-center gap-2 rounded-full border border-white/15 bg-white/5 px-4 py-2 text-xs font-semibold text-white transition hover:bg-white/10 disabled:opacity-60"
            >
              {isGeneratingGapQuestions ? (
                <Loader2 className="h-4 w-4 animate-spin" />
              ) : (
                <Sparkles className="h-4 w-4 text-lime-400" />
              )}
              <span>
                {isGeneratingGapQuestions
                  ? t('jobs.generatingGapQuestions')
                  : t('jobs.generateGapQuestions')}
              </span>
            </button>
          </div>
        </div>

        {notice && (
          <p
            role="status"
            aria-live="polite"
            className="mt-4 flex items-center gap-2 rounded-xl border border-lime-400/30 bg-lime-400/10 px-4 py-2.5 text-sm text-lime-300"
          >
            <CheckCircle2 className="h-4 w-4 shrink-0 text-lime-400" />
            <span>{notice}</span>
          </p>
        )}

        {tab === 'analysis' ? (
          <>
            {job.fitAnalysis?.justificativa && (
              <p className="mt-4 text-sm leading-relaxed text-slate-300">{job.fitAnalysis.justificativa}</p>
            )}

            {strengths.length > 0 && (
              <div className="mt-4">
                <h5 className="text-xs font-semibold uppercase tracking-wider text-lime-400">
                  {t('jobs.strengthsTitle')}
                </h5>
                <ul className="mt-2 space-y-1.5 text-sm text-slate-300">
                  {strengths.map((s, idx) => (
                    <li key={idx} className="flex items-start gap-2">
                      <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-lime-400" />
                      <span>{s}</span>
                    </li>
                  ))}
                </ul>
              </div>
            )}

            {gaps.length > 0 && (
              <div className="mt-5">
                <h5 className="text-xs font-semibold uppercase tracking-wider text-violet-300">
                  {t('jobs.gapsTitle')}
                </h5>
                <div className="mt-2 grid grid-cols-1 gap-2.5 md:grid-cols-2">
                  {gaps.map((g, idx) => (
                    <div key={idx} className="rounded-xl border border-white/10 bg-[#0b0b12] p-3.5 text-sm">
                      <div className="flex items-center justify-between gap-2 font-semibold text-white">
                        <span>{g.topico}</span>
                        <span className="rounded-full bg-violet-500/20 px-2 py-0.5 text-[10px] uppercase text-violet-300">
                          {g.prioridade}
                        </span>
                      </div>
                      <p className="mt-1.5 text-xs leading-relaxed text-slate-400">{g.plano_estudo}</p>
                    </div>
                  ))}
                </div>
              </div>
            )}
          </>
        ) : (
          <div className="mt-5 space-y-5 border-t border-white/10 pt-5">
            <div>
              <h5 className="text-xs font-semibold uppercase tracking-wider text-lime-400">
                {t('jobs.milestonesPrompt')}
              </h5>
              <p className="mt-1 text-xs leading-relaxed text-slate-400">
                {t('jobs.milestonesRelevanceHint')}
              </p>
              {relevantMilestones.length > 0 ? (
                <div className="mt-3 grid grid-cols-1 gap-2.5 md:grid-cols-2">
                  {relevantMilestones.map(({ milestone: m, matchedTerms, matchedGaps }) => {
                    const checked = selectedIds.includes(m.id);
                    return (
                      <label
                        key={m.id}
                        className={`flex cursor-pointer items-start gap-3 rounded-xl border p-3 text-xs transition ${
                          checked
                            ? 'border-lime-400/50 bg-lime-400/10'
                            : 'border-white/10 bg-[#0b0b12] hover:border-white/20'
                        }`}
                      >
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() => onToggleMilestone(job.id, m.id)}
                          className="mt-0.5 h-4 w-4 rounded accent-lime-400"
                        />
                        <div className="space-y-1">
                          <div className="flex flex-wrap items-center gap-1.5 font-semibold text-white">
                            <span>{m.title}</span>
                            <span className="rounded-full bg-violet-500/20 px-2 py-0.5 text-[10px] text-violet-300">
                              {m.category}
                            </span>
                          </div>
                          <p className="leading-relaxed text-slate-400">{m.description}</p>
                          {matchedTerms.length > 0 && (
                            <p className="text-[11px] text-lime-300">
                              {t('jobs.milestoneMatches', { terms: matchedTerms.join(', ') })}
                            </p>
                          )}
                          {matchedGaps.length > 0 && (
                            <p className="text-[11px] text-violet-300">
                              {t('jobs.milestoneCoversGap', { gaps: matchedGaps.join('; ') })}
                            </p>
                          )}
                        </div>
                      </label>
                    );
                  })}
                </div>
              ) : (
                <p className="mt-3 text-xs text-slate-400">{t('jobs.milestonesNoneRelevant')}</p>
              )}
              {otherMilestones.length > 0 && (
                <details className="mt-3">
                  <summary className="cursor-pointer text-xs font-semibold text-slate-400 hover:text-slate-200">
                    {t('jobs.milestonesOthers', { count: otherMilestones.length })}
                  </summary>
                  <div className="mt-2.5 grid grid-cols-1 gap-2.5 md:grid-cols-2">
                    {otherMilestones.map(({ milestone: m }) => {
                      const checked = selectedIds.includes(m.id);
                      return (
                        <label
                          key={m.id}
                          className={`flex cursor-pointer items-start gap-3 rounded-xl border p-3 text-xs transition ${
                            checked
                              ? 'border-lime-400/50 bg-lime-400/10'
                              : 'border-white/10 bg-[#0b0b12] hover:border-white/20'
                          }`}
                        >
                          <input
                            type="checkbox"
                            checked={checked}
                            onChange={() => onToggleMilestone(job.id, m.id)}
                            className="mt-0.5 h-4 w-4 rounded accent-lime-400"
                          />
                          <div className="space-y-1">
                            <div className="flex flex-wrap items-center gap-1.5 font-semibold text-white">
                              <span>{m.title}</span>
                              <span className="rounded-full bg-violet-500/20 px-2 py-0.5 text-[10px] text-violet-300">
                                {m.category}
                              </span>
                            </div>
                            <p className="leading-relaxed text-slate-400">{m.description}</p>
                          </div>
                        </label>
                      );
                    })}
                  </div>
                </details>
              )}
              <p className="mt-3 text-xs leading-relaxed text-slate-500">
                {t('jobs.milestonesPrepHint')}
                {gapsWithoutMilestone.length > 0 &&
                  ` ${t('jobs.milestonesGapsWithout', {
                    gaps: gapsWithoutMilestone.map((g) => g.topico).join('; '),
                  })}`}
              </p>
            </div>

            <form
              onSubmit={onAddMilestone}
              className="space-y-3 rounded-xl border border-white/10 bg-[#0b0b12] p-4"
            >
              <div className="flex items-center gap-1.5 text-xs font-semibold text-slate-300">
                <Plus className="h-3.5 w-3.5 text-lime-400" />
                <span>{t('jobs.addMilestoneTitle')}</span>
              </div>
              <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
                <input
                  type="text"
                  value={newMilestoneTitle}
                  onChange={(e) => onNewMilestoneTitleChange(e.target.value)}
                  placeholder={t('jobs.milestoneTitlePlaceholder')}
                  className="rounded-lg border border-white/10 bg-[#11111b] px-3 py-2 text-xs text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none"
                />
                <input
                  type="text"
                  value={newMilestoneTags}
                  onChange={(e) => onNewMilestoneTagsChange(e.target.value)}
                  placeholder={t('jobs.milestoneTagsPlaceholder')}
                  className="rounded-lg border border-white/10 bg-[#11111b] px-3 py-2 text-xs text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none"
                />
              </div>
              <div className="flex flex-col gap-2 sm:flex-row">
                <input
                  type="text"
                  value={newMilestoneDesc}
                  onChange={(e) => onNewMilestoneDescChange(e.target.value)}
                  placeholder={t('jobs.milestoneDescPlaceholder')}
                  className="flex-1 rounded-lg border border-white/10 bg-[#11111b] px-3 py-2 text-xs text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none"
                />
                <button
                  type="submit"
                  disabled={isAddingMilestone || !newMilestoneTitle.trim() || !newMilestoneDesc.trim()}
                  className="rounded-full border border-white/15 bg-white/10 px-4 py-2 text-xs font-semibold text-white hover:bg-white/15 disabled:opacity-50"
                >
                  {isAddingMilestone ? t('jobs.savingMilestone') : t('jobs.saveMilestone')}
                </button>
              </div>
            </form>

            <div className="flex flex-wrap items-center gap-3">
              <button
                type="button"
                disabled={isAtsBusy}
                onClick={() => void onPreviewAts(job.id)}
                className="inline-flex items-center gap-2 rounded-full border border-violet-500/50 bg-violet-600/20 px-4 py-2 text-xs font-semibold text-violet-200 transition hover:bg-violet-600/30 disabled:opacity-60"
              >
                {isAtsBusy ? <Loader2 className="h-4 w-4 animate-spin" /> : <Eye className="h-4 w-4" />}
                <span>{t('jobs.previewAtsButton')}</span>
              </button>

              <button
                type="button"
                disabled={isAtsBusy}
                onClick={() => void onDownloadAts(job.id, 'pdf')}
                className="inline-flex items-center gap-2 rounded-full bg-lime-400 px-4 py-2 text-xs font-bold text-slate-950 transition hover:bg-lime-300 disabled:opacity-60"
              >
                <FileDown className="h-4 w-4" />
                <span>{t('jobs.downloadPdfButton')}</span>
              </button>

              <button
                type="button"
                disabled={isAtsBusy}
                onClick={() => void onDownloadAts(job.id, 'docx')}
                className="inline-flex items-center gap-2 rounded-full border border-white/15 bg-white/5 px-4 py-2 text-xs font-semibold text-white transition hover:bg-white/10 disabled:opacity-60"
              >
                <FileDown className="h-4 w-4 text-lime-400" />
                <span>{t('jobs.downloadDocxButton')}</span>
              </button>
            </div>

            {preview && (
              <div className="space-y-2">
                <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-slate-400">
                  <span>
                    {t('jobs.previewHeader', {
                      lang: preview.language.toUpperCase(),
                      fileName: preview.fileName,
                    })}
                    {preview.generatedAt && (
                      <>
                        {' · '}
                        {t('jobs.previewGeneratedAt', {
                          when: formatLogTimestamp(preview.generatedAt, i18n.language),
                        })}
                      </>
                    )}
                    {preview.fromCache && <> · {t('jobs.previewFromCache')}</>}
                  </span>
                  <button
                    type="button"
                    disabled={isAtsBusy}
                    onClick={() => void onPreviewAts(job.id, true)}
                    className="rounded-full border border-white/15 bg-white/5 px-3 py-1 text-[11px] font-semibold text-white transition hover:bg-white/10 disabled:opacity-60"
                  >
                    {t('jobs.regenerateAtsButton')}
                  </button>
                </div>
                {preview.coverage && (
                  <div className="rounded-xl border border-white/10 bg-white/5 px-4 py-3 text-xs text-slate-300">
                    <p className="font-semibold text-white">
                      {t('jobs.coverageTitle', {
                        present: preview.coverage.keywordsPresent,
                        total: preview.coverage.keywordsTotal,
                      })}
                    </p>
                    {preview.coverage.missingKeywords.length > 0 && (
                      <p className="mt-1">
                        {t('jobs.coverageMissing', {
                          terms: preview.coverage.missingKeywords.join(', '),
                        })}
                      </p>
                    )}
                    {(preview.coverage.missingButInInventory?.length ?? 0) > 0 && (
                      <p className="mt-1 font-semibold text-amber-300">
                        {t('jobs.coverageMissingButInInventory', {
                          terms: preview.coverage.missingButInInventory!.join(', '),
                        })}
                      </p>
                    )}
                    {(preview.coverage.evidenceAdvisory?.items.some(
                      (item) => item.verdict === 'evidenced',
                    ) ?? false) && (
                      <p className="mt-1 text-sky-300">
                        {t('jobs.coverageEvidenceAdvisory', {
                          terms: preview.coverage.evidenceAdvisory!.items
                            .filter((item) => item.verdict === 'evidenced')
                            .map((item) =>
                              item.probability != null
                                ? `${item.term} (${Math.round(item.probability * 100)}%)`
                                : item.term,
                            )
                            .join(', '),
                        })}
                      </p>
                    )}
                    <p className="mt-1 text-slate-400">
                      {t('jobs.coverageSizes', {
                        skills: preview.coverage.skillsCount,
                        experiences: preview.coverage.experiencesCount,
                        bullets: preview.coverage.bulletsCount,
                        projects: preview.coverage.projectsCount,
                        qaSelected: preview.coverage.profileQaSelected,
                        qaTotal: preview.coverage.profileQaTotal,
                      })}
                    </p>
                  </div>
                )}
                {/* sandbox vazio: o HTML do preview (currículo/descrição/LLM)
                    não executa script nem acessa a origem do app. */}
                <iframe
                  title={t('jobs.previewIframeTitle', { id: job.id })}
                  srcDoc={preview.html}
                  sandbox=""
                  referrerPolicy="no-referrer"
                  className="h-[520px] w-full rounded-xl border border-white/15 bg-white"
                />
              </div>
            )}
          </div>
        )}
      </div>
  );
}
