import { useEffect, useState, type DragEvent } from 'react';
import {
  AlertTriangle,
  CheckCircle2,
  FileSearch,
  Loader2,
  ShieldCheck,
  XCircle,
} from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { auditAtsPdf, getJobs } from '../services/api';
import type {
  AtsCheckerCheck,
  AtsCheckerReport,
  JobOfferResponse,
} from '../types/api';

const MAX_FILE_BYTES = 10 * 1024 * 1024;
const STATUS_ORDER = ['fail', 'warn', 'pass'] as const;
const KNOWN_ERROR_CODES = [
  'file_required',
  'file_too_large',
  'not_a_pdf',
  'invalid_pdf',
  'job_not_found',
] as const;

function errorCodeOf(err: unknown): string | null {
  if (err && typeof err === 'object' && 'code' in err) {
    const code = (err as { code?: unknown }).code;
    if (typeof code === 'string' && (KNOWN_ERROR_CODES as readonly string[]).includes(code)) {
      return code;
    }
  }
  return null;
}

/**
 * ATS Checker (spec 001, fase 2): upload de PDF externo + relatório
 * determinístico agrupado por status. O arquivo não é persistido — a
 * tela afirma isso e o backend audita só em memória.
 */
export function AtsCheckerPage() {
  const { t, i18n } = useTranslation();
  const [jobs, setJobs] = useState<JobOfferResponse[]>([]);
  const [jobsError, setJobsError] = useState<string | null>(null);
  const [selectedJobId, setSelectedJobId] = useState<string>('');
  const [file, setFile] = useState<File | null>(null);
  const [report, setReport] = useState<AtsCheckerReport | null>(null);
  const [isAuditing, setIsAuditing] = useState(false);
  const [isDragging, setIsDragging] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    getJobs()
      .then((data) => {
        if (active) setJobs(data);
      })
      .catch(() => {
        // Sem vagas a auditoria continua válida; só o comparativo some.
        if (active) setJobsError(t('atsChecker.errors.loadJobsFailed'));
      });
    return () => {
      active = false;
    };
    // t fora das deps: recarregar vagas a cada troca de idioma é desperdício.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const formatBytes = (bytes: number): string => {
    if (bytes >= 1024 * 1024) {
      return `${(bytes / (1024 * 1024)).toLocaleString(i18n.language, {
        maximumFractionDigits: 2,
      })} ${t('atsChecker.units.mb')}`;
    }
    if (bytes >= 1024) {
      return `${(bytes / 1024).toLocaleString(i18n.language, {
        maximumFractionDigits: 1,
      })} ${t('atsChecker.units.kb')}`;
    }
    return `${bytes.toLocaleString(i18n.language)} ${t('atsChecker.units.bytes')}`;
  };

  const acceptFile = (candidate: File | null) => {
    setError(null);
    setReport(null);
    if (!candidate) {
      setFile(null);
      return;
    }
    const looksPdf =
      candidate.type === 'application/pdf' ||
      candidate.name.toLowerCase().endsWith('.pdf');
    if (!looksPdf) {
      setFile(null);
      setError(t('atsChecker.errors.not_a_pdf'));
      return;
    }
    if (candidate.size > MAX_FILE_BYTES) {
      setFile(null);
      setError(t('atsChecker.errors.file_too_large'));
      return;
    }
    setFile(candidate);
  };

  const handleDrop = (event: DragEvent<HTMLDivElement>) => {
    event.preventDefault();
    setIsDragging(false);
    acceptFile(event.dataTransfer.files?.[0] ?? null);
  };

  const handleAudit = async () => {
    if (!file) {
      setError(t('atsChecker.errors.file_required'));
      return;
    }
    setIsAuditing(true);
    setError(null);
    try {
      const jobId = selectedJobId ? Number(selectedJobId) : null;
      setReport(await auditAtsPdf(file, jobId));
    } catch (err) {
      const code = errorCodeOf(err);
      setReport(null);
      setError(
        code
          ? t(`atsChecker.errors.${code}`)
          : err instanceof Error
            ? err.message
            : t('atsChecker.errors.generic'),
      );
    } finally {
      setIsAuditing(false);
    }
  };

  const statusBadge = (status: string) => {
    const base =
      'inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-[11px] font-semibold';
    if (status === 'pass') {
      return (
        <span className={`${base} bg-lime-400/15 text-lime-300`}>
          <CheckCircle2 className="h-3.5 w-3.5" />
          {t('atsChecker.status.pass')}
        </span>
      );
    }
    if (status === 'warn') {
      return (
        <span className={`${base} bg-amber-400/15 text-amber-300`}>
          <AlertTriangle className="h-3.5 w-3.5" />
          {t('atsChecker.status.warn')}
        </span>
      );
    }
    return (
      <span className={`${base} bg-red-500/15 text-red-300`}>
        <XCircle className="h-3.5 w-3.5" />
        {t('atsChecker.status.fail')}
      </span>
    );
  };

  const evidenceValue = (key: string, value: number): string => {
    if (key === 'bytes') return formatBytes(value);
    if (key === 'coveragePercent') return `${value.toLocaleString(i18n.language)}%`;
    return value.toLocaleString(i18n.language);
  };

  const renderCheck = (check: AtsCheckerCheck) => (
    <li
      key={check.code}
      className="rounded-2xl border border-white/10 bg-[#0b0b12] p-4"
    >
      <div className="flex flex-wrap items-center gap-2">
        <h4 className="text-sm font-semibold text-white">
          {t(`atsChecker.checks.${check.code}.title`, { defaultValue: check.code })}
        </h4>
        {statusBadge(check.status)}
        {check.heuristic && (
          <span
            title={t('atsChecker.heuristicNote')}
            className="inline-flex items-center rounded-full border border-violet-400/40 bg-violet-500/10 px-2.5 py-0.5 text-[11px] font-medium text-violet-300"
          >
            {t('atsChecker.heuristic')}
          </span>
        )}
      </div>
      <p className="mt-1 text-xs text-slate-400">
        {t(`atsChecker.checks.${check.code}.description`, { defaultValue: '' })}
      </p>

      {Object.keys(check.evidence).length > 0 && (
        <div className="mt-3">
          <span className="text-[11px] font-semibold tracking-wide text-slate-400 uppercase">
            {t('atsChecker.evidenceLabel')}
          </span>
          <dl className="mt-1 flex flex-wrap gap-x-5 gap-y-1 text-xs text-slate-300">
            {Object.entries(check.evidence).map(([key, value]) => (
              <div key={key} className="inline-flex gap-1.5">
                <dt className="text-slate-400">
                  {t(`atsChecker.evidence.${key}`, { defaultValue: key })}:
                </dt>
                <dd className="font-semibold text-slate-100">
                  {evidenceValue(key, value)}
                </dd>
              </div>
            ))}
          </dl>
        </div>
      )}

      {check.items.length > 0 && (
        <div className="mt-3">
          <span className="text-[11px] font-semibold tracking-wide text-slate-400 uppercase">
            {t('atsChecker.itemsLabel')}
          </span>
          <ul className="mt-1.5 flex flex-wrap gap-1.5">
            {check.items.map((item) => (
              <li
                key={item}
                className="rounded-full border border-white/10 bg-white/5 px-2.5 py-0.5 text-[11px] text-slate-200"
              >
                {t(`atsChecker.itemLabels.${item}`, { defaultValue: item })}
              </li>
            ))}
          </ul>
        </div>
      )}
    </li>
  );

  return (
    <div className="space-y-6">
      <div className="glass-card rounded-2xl p-6 shadow-xl">
        <h2 className="text-lg font-semibold text-white">{t('atsChecker.title')}</h2>
        <p className="mt-1 text-sm text-slate-400">{t('atsChecker.subtitle')}</p>
        <p className="mt-3 inline-flex items-start gap-2 rounded-xl border border-lime-400/25 bg-lime-400/10 px-3.5 py-2.5 text-xs text-lime-200">
          <ShieldCheck className="mt-0.5 h-4 w-4 shrink-0" />
          <span>{t('atsChecker.privacyNote')}</span>
        </p>

        <div
          onDragOver={(event) => {
            event.preventDefault();
            setIsDragging(true);
          }}
          onDragLeave={() => setIsDragging(false)}
          onDrop={handleDrop}
          className={`mt-5 rounded-2xl border border-dashed p-6 text-center transition ${
            isDragging
              ? 'border-lime-400/70 bg-lime-400/10'
              : 'border-white/15 bg-[#0b0b12]'
          }`}
        >
          <FileSearch className="mx-auto h-8 w-8 text-violet-400" />
          <p className="mt-2 text-sm font-semibold text-white">
            {t('atsChecker.dropTitle')}
          </p>
          <p className="mt-1 text-xs text-slate-400">{t('atsChecker.dropHint')}</p>
          <div className="mt-4 text-left">
            <label
              htmlFor="atsCheckerFile"
              className="block text-xs font-medium text-slate-300"
            >
              {t('atsChecker.fileLabel')}
            </label>
            <input
              id="atsCheckerFile"
              type="file"
              accept="application/pdf,.pdf"
              onChange={(event) => acceptFile(event.target.files?.[0] ?? null)}
              className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#11111b] px-3.5 py-2.5 text-sm text-slate-200 file:mr-3 file:rounded-full file:border-0 file:bg-violet-600 file:px-3 file:py-1 file:text-xs file:font-semibold file:text-white focus:border-violet-500 focus:outline-none"
            />
          </div>
          {file && (
            <div className="mt-3 flex flex-wrap items-center justify-center gap-3 text-xs text-slate-300">
              <span>
                {t('atsChecker.selectedFile', {
                  name: file.name,
                  size: formatBytes(file.size),
                })}
              </span>
              <button
                type="button"
                onClick={() => acceptFile(null)}
                className="rounded-full border border-white/15 bg-white/5 px-3 py-1 font-medium text-slate-200 hover:bg-white/10"
              >
                {t('atsChecker.removeFile')}
              </button>
            </div>
          )}
        </div>

        <div className="mt-5">
          <label
            htmlFor="atsCheckerJob"
            className="block text-xs font-medium text-slate-300"
          >
            {t('atsChecker.jobLabel')}
          </label>
          <select
            id="atsCheckerJob"
            value={selectedJobId}
            onChange={(event) => setSelectedJobId(event.target.value)}
            className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
          >
            <option value="">{t('atsChecker.jobNone')}</option>
            {jobs.map((job) => (
              <option key={job.id} value={job.id}>
                #{job.id} — {job.title} ({job.company})
              </option>
            ))}
          </select>
          {jobsError && <p className="mt-2 text-xs text-amber-300">{jobsError}</p>}
        </div>

        {error && (
          <div
            role="alert"
            className="mt-4 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300"
          >
            {error}
          </div>
        )}

        <button
          type="button"
          disabled={!file || isAuditing}
          onClick={() => void handleAudit()}
          className="mt-5 inline-flex items-center gap-2 rounded-full bg-lime-400 px-5 py-2 text-xs font-bold text-slate-950 transition hover:bg-lime-300 disabled:cursor-not-allowed disabled:opacity-50"
        >
          {isAuditing ? (
            <Loader2 className="h-4 w-4 animate-spin" />
          ) : (
            <FileSearch className="h-4 w-4" />
          )}
          <span>{isAuditing ? t('atsChecker.auditing') : t('atsChecker.auditButton')}</span>
        </button>
      </div>

      {report && (
        <div className="glass-card rounded-2xl p-6 shadow-xl">
          <div className="flex flex-wrap items-center gap-6">
            <div>
              <span className="block text-[11px] font-semibold tracking-wide text-slate-400 uppercase">
                {t('atsChecker.scoreLabel')}
              </span>
              <span className="text-4xl font-bold text-white">
                {t('atsChecker.scoreValue', { score: report.score })}
              </span>
            </div>
            <dl className="flex flex-wrap gap-x-6 gap-y-2 text-sm">
              <div>
                <dt className="text-[11px] text-slate-400 uppercase">
                  {t('atsChecker.summary.pageCount')}
                </dt>
                <dd className="font-semibold text-slate-100">
                  {report.pageCount.toLocaleString(i18n.language)}
                </dd>
              </div>
              <div>
                <dt className="text-[11px] text-slate-400 uppercase">
                  {t('atsChecker.summary.wordCount')}
                </dt>
                <dd className="font-semibold text-slate-100">
                  {report.wordCount.toLocaleString(i18n.language)}
                </dd>
              </div>
              <div>
                <dt className="text-[11px] text-slate-400 uppercase">
                  {t('atsChecker.summary.fileSize')}
                </dt>
                <dd className="font-semibold text-slate-100">
                  {formatBytes(report.fileSizeBytes)}
                </dd>
              </div>
            </dl>
            <span className="text-xs text-slate-400">
              {t('atsChecker.summary.generatedAt', {
                date: new Date(report.generatedAt).toLocaleString(i18n.language),
              })}
            </span>
          </div>

          {report.keywords && (
            <div className="mt-6 rounded-2xl border border-white/10 bg-[#0b0b12] p-4">
              <h3 className="text-sm font-semibold text-white">
                {t('atsChecker.keywordsTitle')}
              </h3>
              <p className="mt-1 text-sm text-slate-300">
                {t('atsChecker.keywordsSummary', {
                  present: report.keywords.present,
                  total: report.keywords.total,
                })}
              </p>
              {report.keywords.missing.length > 0 ? (
                <>
                  <span className="mt-3 block text-[11px] font-semibold tracking-wide text-slate-400 uppercase">
                    {t('atsChecker.missingKeywords')}
                  </span>
                  <ul className="mt-1.5 flex flex-wrap gap-1.5">
                    {report.keywords.missing.map((term) => (
                      <li
                        key={term}
                        className="rounded-full border border-amber-400/40 bg-amber-400/10 px-2.5 py-0.5 text-[11px] font-medium text-amber-200"
                      >
                        {term}
                      </li>
                    ))}
                  </ul>
                </>
              ) : (
                <p className="mt-2 text-xs text-lime-300">
                  {t('atsChecker.noMissingKeywords')}
                </p>
              )}
            </div>
          )}

          {STATUS_ORDER.map((status) => {
            const group = report.checks.filter((check) => check.status === status);
            if (group.length === 0) return null;
            return (
              <section key={status} className="mt-6">
                <h3 className="text-sm font-semibold text-white">
                  {t(`atsChecker.groups.${status}`)} ({group.length})
                </h3>
                <ul className="mt-3 space-y-3">{group.map(renderCheck)}</ul>
              </section>
            );
          })}
        </div>
      )}
    </div>
  );
}
