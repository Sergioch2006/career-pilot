import { JobCard } from './JobCard';
import { formatLogTimestamp } from '../lib/format';
import {
  PIPELINE_STATUSES,
  countJobsByPipeline,
  filterJobsByPipeline,
} from '../lib/jobs';
import { useEffect, useState } from 'react';
import {
  Activity,
  CheckCircle2,
  Loader2,
  Sparkles,
} from 'lucide-react';
import { useTranslation } from 'react-i18next';
import {
  analyzeJobOffer,
  createMilestone,
  downloadCustomAtsResume,
  downloadJobInterviewPdf,
  generateCustomAtsPreview,
  generatePrepQuestionsFromJob,
  updatePipelineStatus,
  getJobs,
  getLatestProfile,
  getMilestones,
  getTelemetryLogs,
} from '../services/api';
import type {
  AtsResumePreviewResponse,
  JobOfferResponse,
  ProjectMilestoneItem,
  TelemetryLogsResponse,
} from '../types/api';


export function JobOffersPage() {
  const { t, i18n } = useTranslation();
  const [jobs, setJobs] = useState<JobOfferResponse[]>([]);
  const [milestones, setMilestones] = useState<ProjectMilestoneItem[]>([]);
  const [selectedMilestonesByJob, setSelectedMilestonesByJob] = useState<Record<number, number[]>>({});
  const [activeJobTab, setActiveJobTab] = useState<Record<number, 'analysis' | 'ats'>>({});
  const [previewByJob, setPreviewByJob] = useState<Record<number, AtsResumePreviewResponse | null>>({});

  const [title, setTitle] = useState('');
  const [company, setCompany] = useState('');
  const [url, setUrl] = useState('');
  const [description, setDescription] = useState('');

  const [newMilestoneTitle, setNewMilestoneTitle] = useState('');
  const [newMilestoneDesc, setNewMilestoneDesc] = useState('');
  const [newMilestoneTags, setNewMilestoneTags] = useState('');
  const [isAddingMilestone, setIsAddingMilestone] = useState(false);

  const [isLoading, setIsLoading] = useState(true);
  const [isAnalyzing, setIsAnalyzing] = useState(false);
  const [downloadingGuideId, setDownloadingGuideId] = useState<number | null>(null);
  const [generatingGapQuestionsId, setGeneratingGapQuestionsId] = useState<number | null>(null);
  const [atsBusyJobId, setAtsBusyJobId] = useState<number | null>(null);
  const [atsSavedNotice, setAtsSavedNotice] = useState<string | null>(null);
  const [telemetry, setTelemetry] = useState<TelemetryLogsResponse | null>(null);
  const [activeProfileName, setActiveProfileName] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [pipelineFilter, setPipelineFilter] = useState<string>('all');
  const [noticeByJob, setNoticeByJob] = useState<Record<number, string>>({});

  const filteredJobs = filterJobsByPipeline(jobs, pipelineFilter);

  const loadData = async () => {
    setIsLoading(true);
    setError(null);
    try {
      const [jobsData, milestonesData, telemetryData, activeProfile] = await Promise.all([
        getJobs(),
        getMilestones().catch(() => [] as ProjectMilestoneItem[]),
        getTelemetryLogs().catch(() => null),
        getLatestProfile().catch(() => null),
      ]);
      setJobs(jobsData);
      setMilestones(milestonesData);
      setTelemetry(telemetryData);
      setActiveProfileName(activeProfile ? activeProfile.fullName || `#${activeProfile.id}` : null);
    } catch (err) {
      setError(err instanceof Error ? err.message : t('jobs.errors.loadFailed'));
    } finally {
      setIsLoading(false);
    }
  };

  // Toda ação que chama IA grava telemetria no backend; recarrega o painel
  // ao final (sucesso ou falha) para não precisar de F5.
  const refreshTelemetry = async () => {
    const updated = await getTelemetryLogs().catch(() => null);
    if (updated) setTelemetry(updated);
  };

  useEffect(() => {
    void loadData();
  }, []);

  useEffect(() => {
    const hasReanalyzing = jobs.some((j) => j.analysisStatus === 'Reanalyzing');
    if (!hasReanalyzing) return;

    const timer = setInterval(() => {
      void Promise.all([
        getJobs().then(setJobs).catch(() => {}),
        getTelemetryLogs().then((t) => setTelemetry(t)).catch(() => {}),
      ]);
    }, 3000);

    return () => clearInterval(timer);
  }, [jobs]);

  const getSelectedIds = (jobId: number): number[] =>
    selectedMilestonesByJob[jobId] ?? milestones.map((m) => m.id);

  const toggleMilestone = (jobId: number, milestoneId: number) => {
    const current = getSelectedIds(jobId);
    const next = current.includes(milestoneId)
      ? current.filter((id) => id !== milestoneId)
      : [...current, milestoneId];
    setSelectedMilestonesByJob((prev) => ({ ...prev, [jobId]: next }));
  };

  const handleAddMilestone = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!newMilestoneTitle.trim() || !newMilestoneDesc.trim()) return;

    setIsAddingMilestone(true);
    setError(null);
    try {
      const created = await createMilestone({
        title: newMilestoneTitle.trim(),
        description: newMilestoneDesc.trim(),
        tags: newMilestoneTags.trim() || undefined,
      });
      setMilestones((prev) => [...prev, created]);
      setNewMilestoneTitle('');
      setNewMilestoneDesc('');
      setNewMilestoneTags('');
    } catch (err) {
      setError(err instanceof Error ? err.message : t('jobs.errors.saveMilestoneFailed'));
    } finally {
      setIsAddingMilestone(false);
    }
  };

  const handleAnalyze = async (event: React.FormEvent) => {
    event.preventDefault();
    setError(null);
    setAtsSavedNotice(null);

    if (!description.trim() && !url.trim()) {
      setError(t('jobs.errors.missingDescriptionOrUrl'));
      return;
    }

    setIsAnalyzing(true);
    try {
      const created = await analyzeJobOffer({
        title: title.trim() || undefined,
        company: company.trim() || undefined,
        url: url.trim() || undefined,
        description: description.trim() || undefined,
      });
      setJobs((prev) => [created, ...prev]);
      setTitle('');
      setCompany('');
      setUrl('');
      setDescription('');
      await refreshTelemetry();
    } catch (err) {
      setError(err instanceof Error ? err.message : t('jobs.errors.analyzeFailed'));
    } finally {
      setIsAnalyzing(false);
    }
  };

  const handleDownloadGuidePdf = async (jobId: number) => {
    setDownloadingGuideId(jobId);
    setError(null);
    try {
      await downloadJobInterviewPdf(jobId);
      setNoticeByJob((prev) => ({ ...prev, [jobId]: t('jobs.guideDownloaded') }));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('jobs.errors.guidePdfFailed'));
    } finally {
      setDownloadingGuideId(null);
      void refreshTelemetry();
    }
  };

  const handlePipelineStatusChange = async (jobId: number, status: string) => {
    setError(null);
    try {
      const updated = await updatePipelineStatus(jobId, status);
      setJobs((prev) => prev.map((j) => (j.id === updated.id ? { ...j, ...updated } : j)));
      setNoticeByJob((prev) => ({
        ...prev,
        [jobId]: t('jobs.pipelineUpdated', {
          status: t(`jobs.pipeline.${status}`, { defaultValue: status }),
        }),
      }));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('jobs.errors.previewFailed'));
    }
  };

  const handleGenerateGapQuestions = async (jobId: number) => {
    setGeneratingGapQuestionsId(jobId);
    setError(null);
    setAtsSavedNotice(null);
    try {
      const created = await generatePrepQuestionsFromJob(jobId);
      setNoticeByJob((prev) => ({
        ...prev,
        [jobId]: t('jobs.gapQuestionsGenerated', { count: created.length }),
      }));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('jobs.errors.previewFailed'));
    } finally {
      setGeneratingGapQuestionsId(null);
      void refreshTelemetry();
    }
  };

  const handlePreviewAts = async (jobId: number, forceRegenerate = false) => {
    setAtsBusyJobId(jobId);
    setError(null);
    try {
      const preview = await generateCustomAtsPreview(jobId, getSelectedIds(jobId), forceRegenerate);
      setPreviewByJob((prev) => ({ ...prev, [jobId]: preview }));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('jobs.errors.previewFailed'));
    } finally {
      setAtsBusyJobId(null);
      void refreshTelemetry();
    }
  };

  const handleDownloadAts = async (jobId: number, format: 'pdf' | 'docx') => {
    setAtsBusyJobId(jobId);
    setError(null);
    setAtsSavedNotice(null);
    try {
      const fileName = await downloadCustomAtsResume(jobId, getSelectedIds(jobId), format);
      setNoticeByJob((prev) => ({
        ...prev,
        [jobId]: t('jobs.atsSavedNotice', { fileName }),
      }));
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : t('jobs.errors.exportFailed', { format: format.toUpperCase() })
      );
    } finally {
      setAtsBusyJobId(null);
      void refreshTelemetry();
    }
  };

  return (
    <div className="space-y-6">
      {telemetry && telemetry.logs.length > 0 && (
        <div className="glass-card rounded-2xl p-6 shadow-xl">
          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-white/10 pb-3">
            <div>
              <div className="flex items-center gap-2">
                <Activity className="h-4 w-4 text-lime-400" />
                <h3 className="text-sm font-semibold text-white">{t('jobs.telemetry.title')}</h3>
              </div>
              <p className="mt-1 text-xs text-slate-400">
                {t('jobs.telemetry.period', {
                  count: telemetry.summary.totalExecutions,
                  from: formatLogTimestamp(telemetry.logs[telemetry.logs.length - 1].createdAt, i18n.language),
                  to: formatLogTimestamp(telemetry.logs[0].createdAt, i18n.language),
                })}
              </p>
            </div>
            <div className="flex flex-wrap gap-3 text-xs text-slate-400">
              <span>
                {t('jobs.telemetry.executions')}:{' '}
                <strong className="text-white">{telemetry.summary.totalExecutions}</strong>
              </span>
              <span>
                {t('jobs.telemetry.avgLatency')}:{' '}
                <strong className="text-white">{telemetry.summary.avgLatencyMs} ms</strong>
              </span>
              <span>
                {t('jobs.telemetry.tokens')}:{' '}
                <strong className="text-white">
                  {(telemetry.summary.totalInputTokens + telemetry.summary.totalOutputTokens).toLocaleString(
                    i18n.language
                  )}
                </strong>
              </span>
              <span>
                {t('jobs.telemetry.estimatedCost')}:{' '}
                <strong className="text-lime-400">${telemetry.summary.totalEstimatedCostUsd.toFixed(6)}</strong>
              </span>
            </div>
          </div>

          <div className="mt-3 overflow-x-auto">
            <table className="w-full text-left text-xs text-slate-300">
              <thead className="border-b border-white/10 text-[11px] uppercase text-slate-500">
                <tr>
                  <th className="py-2 pr-3">{t('jobs.telemetry.colWhen')}</th>
                  <th className="py-2 pr-3">{t('jobs.telemetry.colOperation')}</th>
                  <th className="py-2 pr-3">{t('jobs.telemetry.colProvider')}</th>
                  <th className="py-2 pr-3">{t('jobs.telemetry.colModel')}</th>
                  <th className="py-2 pr-3">{t('jobs.telemetry.colLatency')}</th>
                  <th className="py-2 pr-3">{t('jobs.telemetry.colTokens')}</th>
                  <th className="py-2">{t('jobs.telemetry.colCost')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {telemetry.logs.slice(0, 5).map((log) => (
                  <tr key={log.id}>
                    <td className="whitespace-nowrap py-2 pr-3 text-slate-400">
                      {formatLogTimestamp(log.createdAt, i18n.language)}
                    </td>
                    <td className="py-2 pr-3 text-slate-300">{log.operation}</td>
                    <td className="py-2 pr-3 font-medium text-white">
                      {log.provider}
                      {log.usedFallback && (
                        <span className="ml-1.5 rounded-full bg-amber-500/20 px-1.5 py-0.5 text-[10px] text-amber-300">
                          {t('jobs.telemetry.fallbackBadge')}
                        </span>
                      )}
                    </td>
                    <td className="py-2 pr-3 text-slate-400">{log.model}</td>
                    <td className="py-2 pr-3">{log.latencyMs} ms</td>
                    <td className="py-2 pr-3">
                      {log.inputTokens} / {log.outputTokens}
                    </td>
                    <td className="py-2 text-lime-400">${log.estimatedCostUsd.toFixed(6)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      <div className="glass-card rounded-2xl p-6 shadow-xl">
        <div className="flex items-center gap-2">
          <span className="inline-flex h-6 w-6 items-center justify-center rounded-full bg-lime-400 text-xs font-bold text-slate-950">
            1
          </span>
          <h2 className="text-lg font-semibold text-white">{t('jobs.formTitle')}</h2>
        </div>
        <p className="mt-1 text-sm text-slate-400">{t('jobs.formSubtitle')}</p>
        {activeProfileName && (
          <p className="mt-2 inline-flex items-center gap-1 rounded-full bg-lime-400/15 px-2.5 py-0.5 text-[11px] font-semibold text-lime-300">
            {t('jobs.comparingWith', { name: activeProfileName })}
          </p>
        )}

        <form onSubmit={handleAnalyze} className="mt-5 space-y-4">
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <div>
              <label htmlFor="jobTitle" className="block text-xs font-medium text-slate-300">
                {t('jobs.titleLabel')} <span className="text-slate-500">{t('jobs.optional')}</span>
              </label>
              <input
                id="jobTitle"
                type="text"
                value={title}
                onChange={(e) => setTitle(e.target.value)}
                placeholder={t('jobs.titlePlaceholder')}
                className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
              />
            </div>

            <div>
              <label htmlFor="jobCompany" className="block text-xs font-medium text-slate-300">
                {t('jobs.companyLabel')} <span className="text-slate-500">{t('jobs.optional')}</span>
              </label>
              <input
                id="jobCompany"
                type="text"
                value={company}
                onChange={(e) => setCompany(e.target.value)}
                placeholder={t('jobs.companyPlaceholder')}
                className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
              />
            </div>
          </div>

          <div>
            <label htmlFor="jobUrl" className="block text-xs font-medium text-slate-300">
              {t('jobs.urlLabel')} <span className="text-slate-500">{t('jobs.optional')}</span>
            </label>
            <input
              id="jobUrl"
              type="url"
              value={url}
              onChange={(e) => setUrl(e.target.value)}
              placeholder={t('jobs.urlPlaceholder')}
              className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
            />
          </div>

          <div>
            <label htmlFor="jobDescription" className="block text-xs font-medium text-slate-300">
              {t('jobs.descriptionLabel')}
            </label>
            <textarea
              id="jobDescription"
              rows={5}
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder={t('jobs.descriptionPlaceholder')}
              className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white placeholder:text-slate-500 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
            />
          </div>

          {error && (
            <div role="alert" className="rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300">
              {error}
            </div>
          )}

          {atsSavedNotice && (
            <div className="flex items-center gap-2 rounded-xl border border-lime-400/30 bg-lime-400/10 px-4 py-3 text-sm text-lime-300">
              <CheckCircle2 className="h-4 w-4 shrink-0 text-lime-400" />
              <span>{atsSavedNotice}</span>
            </div>
          )}

          <div className="flex justify-end">
            <button
              type="submit"
              disabled={isAnalyzing}
              className="inline-flex items-center gap-2 rounded-full bg-lime-400 px-6 py-2.5 text-sm font-bold text-slate-950 shadow-[0_0_20px_rgba(163,230,53,0.25)] transition hover:bg-lime-300 disabled:opacity-60"
            >
              {isAnalyzing ? <Loader2 className="h-4 w-4 animate-spin" /> : <Sparkles className="h-4 w-4" />}
              <span>{isAnalyzing ? t('jobs.analyzingButton') : t('jobs.analyzeButton')}</span>
            </button>
          </div>
        </form>
      </div>

      <div className="space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h3 className="text-base font-semibold text-white">{t('jobs.listTitle')}</h3>
          <label className="inline-flex items-center gap-2 text-xs text-slate-400">
            <span>{t('jobs.filterLabel')}</span>
            <select
              value={pipelineFilter}
              onChange={(e) => setPipelineFilter(e.target.value)}
              aria-label={t('jobs.filterLabel')}
              className="rounded-full border border-white/10 bg-[#0b0b12] px-3 py-1.5 text-xs text-slate-200 focus:border-violet-500 focus:outline-none"
            >
              <option value="all">{t('jobs.filterAll', { count: jobs.length })}</option>
              {PIPELINE_STATUSES.map((status) => (
                <option key={status} value={status}>
                  {t(`jobs.pipeline.${status}`, { defaultValue: status })} (
                  {countJobsByPipeline(jobs, status)})
                </option>
              ))}
            </select>
          </label>
        </div>
        <p aria-live="polite" className="sr-only">
          {t('jobs.filterCount', { count: filteredJobs.length })}
        </p>

        {isLoading ? (
          <div role="status" className="glass-card flex items-center justify-center gap-2 rounded-2xl py-10 text-sm text-slate-400">
            <Loader2 className="h-4 w-4 animate-spin text-violet-400" />
            <span>{t('jobs.loading')}</span>
          </div>
        ) : filteredJobs.length === 0 ? (
          <div className="glass-card rounded-2xl py-10 text-center text-sm text-slate-400">
            {jobs.length === 0 ? t('jobs.emptyState') : t('jobs.emptyFiltered')}
          </div>
        ) : (
          filteredJobs.map((job) => (
            <JobCard
              key={job.id}
              job={job}
              tab={activeJobTab[job.id] ?? 'analysis'}
              notice={noticeByJob[job.id]}
              isDownloadingGuide={downloadingGuideId === job.id}
              isGeneratingGapQuestions={generatingGapQuestionsId === job.id}
              isAtsBusy={atsBusyJobId === job.id}
              preview={previewByJob[job.id]}
              milestones={milestones}
              selectedMilestoneIds={getSelectedIds(job.id)}
              newMilestoneTitle={newMilestoneTitle}
              newMilestoneDesc={newMilestoneDesc}
              newMilestoneTags={newMilestoneTags}
              isAddingMilestone={isAddingMilestone}
              onTabChange={(jobId, tab) => setActiveJobTab((p) => ({ ...p, [jobId]: tab }))}
              onPipelineStatusChange={(jobId, status) => void handlePipelineStatusChange(jobId, status)}
              onDownloadGuidePdf={(jobId) => void handleDownloadGuidePdf(jobId)}
              onGenerateGapQuestions={(jobId) => void handleGenerateGapQuestions(jobId)}
              onPreviewAts={(jobId, force) => void handlePreviewAts(jobId, force)}
              onDownloadAts={(jobId, format) => void handleDownloadAts(jobId, format)}
              onToggleMilestone={toggleMilestone}
              onNewMilestoneTitleChange={setNewMilestoneTitle}
              onNewMilestoneDescChange={setNewMilestoneDesc}
              onNewMilestoneTagsChange={setNewMilestoneTags}
              onAddMilestone={(event) => void handleAddMilestone(event)}
            />
          ))
        )}
      </div>
    </div>
  );
}
