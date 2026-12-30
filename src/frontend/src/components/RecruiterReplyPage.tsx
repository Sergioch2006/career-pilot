import { useEffect, useState } from 'react';
import { Check, Copy, Download, FileText, Loader2, RefreshCw, Send } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { generateCoverLetter, generateRecruiterReply, getJobs } from '../services/api';
import type { JobOfferResponse } from '../types/api';

function extractReplyText(job: JobOfferResponse | undefined): string {
  const reply = job?.fitAnalysis?.resposta_recrutador;
  if (typeof reply === 'string') return reply;
  // Formato legado { linkedin, whatsapp }: aproveita o primeiro texto.
  return reply?.linkedin ?? reply?.whatsapp ?? '';
}

function extractCoverLetterText(job: JobOfferResponse | undefined): string {
  // Carta persistida (spec 002): reabrir a aba não paga nova chamada de IA.
  return job?.fitAnalysis?.carta_apresentacao ?? '';
}

export function RecruiterReplyPage() {
  const { t } = useTranslation();
  const [jobs, setJobs] = useState<JobOfferResponse[]>([]);
  const [selectedJobId, setSelectedJobId] = useState<number | null>(null);
  const [replyText, setReplyText] = useState('');
  const [isLoading, setIsLoading] = useState(true);
  const [isGenerating, setIsGenerating] = useState(false);
  const [copied, setCopied] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Carta de apresentação (spec 002), mesma aba e mesma vaga selecionada.
  const [coverText, setCoverText] = useState('');
  // Separado do texto: limpar o textarea para reescrever não pode
  // desmontar o editor e voltar ao estado vazio.
  const [hasCover, setHasCover] = useState(false);
  const [coverLanguage, setCoverLanguage] = useState<string | null>(null);
  const [removedTerms, setRemovedTerms] = useState<string[]>([]);
  const [isGeneratingCover, setIsGeneratingCover] = useState(false);
  const [coverCopied, setCoverCopied] = useState(false);
  const [coverError, setCoverError] = useState<string | null>(null);

  const applyJobSelection = (job: JobOfferResponse | undefined) => {
    setReplyText(extractReplyText(job));
    const existing = extractCoverLetterText(job);
    setCoverText(existing);
    setHasCover(existing.length > 0);
    // Idioma/termos removidos só são conhecidos na geração; a carta
    // persistida guarda só o texto, então não afirmamos o que não sabemos.
    setCoverLanguage(null);
    setRemovedTerms([]);
    setCoverError(null);
  };

  useEffect(() => {
    let active = true;
    setIsLoading(true);
    getJobs()
      .then((data) => {
        if (!active) return;
        setJobs(data);
        if (data.length > 0) {
          setSelectedJobId(data[0].id);
          applyJobSelection(data[0]);
        }
      })
      .catch((err) => {
        if (active) setError(err instanceof Error ? err.message : t('reply.errors.loadFailed'));
      })
      .finally(() => {
        if (active) setIsLoading(false);
      });

    return () => {
      active = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const selectedJob = jobs.find((j) => j.id === selectedJobId);

  const handleSelectJob = (id: number) => {
    setSelectedJobId(id);
    setError(null);
    applyJobSelection(jobs.find((j) => j.id === id));
  };

  const handleGenerate = async () => {
    if (!selectedJobId) return;
    setIsGenerating(true);
    setError(null);
    try {
      const updated = await generateRecruiterReply(selectedJobId);
      setJobs((prev) => prev.map((j) => (j.id === updated.id ? updated : j)));
      setReplyText(extractReplyText(updated));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('reply.errors.generateFailed'));
    } finally {
      setIsGenerating(false);
    }
  };

  const handleCopy = async () => {
    if (!replyText.trim()) return;
    await navigator.clipboard.writeText(replyText);
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  const handleGenerateCover = async () => {
    if (!selectedJobId) return;
    setIsGeneratingCover(true);
    setCoverError(null);
    try {
      const result = await generateCoverLetter(selectedJobId);
      setCoverText(result.coverLetter);
      setHasCover(true);
      setCoverLanguage(result.language);
      setRemovedTerms(result.removedUnevidencedTerms ?? []);
      // Reflete a persistência localmente: trocar de vaga e voltar mostra
      // a carta gerada sem nova chamada.
      setJobs((prev) =>
        prev.map((j) =>
          j.id === result.jobId
            ? {
                ...j,
                fitAnalysis: {
                  ...(j.fitAnalysis ?? {}),
                  carta_apresentacao: result.coverLetter,
                },
              }
            : j,
        ),
      );
    } catch (err) {
      setCoverError(
        err instanceof Error ? err.message : t('reply.coverLetter.errors.generateFailed'),
      );
    } finally {
      setIsGeneratingCover(false);
    }
  };

  const handleCopyCover = async () => {
    if (!coverText.trim()) return;
    await navigator.clipboard.writeText(coverText);
    setCoverCopied(true);
    setTimeout(() => setCoverCopied(false), 2000);
  };

  const handleDownloadCover = () => {
    if (!coverText.trim() || !selectedJobId) return;
    const blob = new Blob([coverText], { type: 'text/plain;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `carta-apresentacao-vaga-${selectedJobId}.txt`;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
  };

  const coverLanguageLabel =
    coverLanguage === 'en'
      ? t('reply.coverLetter.languageEn')
      : coverLanguage === 'pt'
        ? t('reply.coverLetter.languagePt')
        : null;

  return (
    <div className="space-y-6">
      <div className="glass-card rounded-2xl p-6 shadow-xl">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 className="text-lg font-semibold text-white">{t('reply.title')}</h2>
            <p className="mt-1 text-sm text-slate-400">{t('reply.subtitle')}</p>
          </div>

          {selectedJob && (
            <button
              type="button"
              disabled={isGenerating}
              onClick={() => void handleGenerate()}
              className="inline-flex items-center gap-2 rounded-full bg-lime-400 px-4 py-2 text-xs font-bold text-slate-950 transition hover:bg-lime-300 disabled:opacity-60"
            >
              {isGenerating ? <Loader2 className="h-4 w-4 animate-spin" /> : <RefreshCw className="h-4 w-4" />}
              <span>{replyText ? t('reply.regenerateButton') : t('reply.generateButton')}</span>
            </button>
          )}
        </div>

        {error && (
          <div className="mt-4 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300">
            {error}
          </div>
        )}

        {isLoading ? (
          <div className="flex items-center justify-center gap-2 py-12 text-sm text-slate-400">
            <Loader2 className="h-4 w-4 animate-spin text-violet-400" />
            <span>{t('reply.loading')}</span>
          </div>
        ) : jobs.length === 0 ? (
          <div className="py-10 text-center text-sm text-slate-400">{t('reply.emptyJobs')}</div>
        ) : (
          <div className="mt-5 space-y-5">
            <div>
              <label htmlFor="jobSelect" className="block text-xs font-medium text-slate-300">
                {t('reply.selectJobLabel')}
              </label>
              <select
                id="jobSelect"
                value={selectedJobId ?? ''}
                onChange={(e) => handleSelectJob(Number(e.target.value))}
                className="mt-1.5 w-full rounded-xl border border-white/10 bg-[#0b0b12] px-3.5 py-2.5 text-sm text-white focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
              >
                {jobs.map((job) => (
                  <option key={job.id} value={job.id}>
                    #{job.id} — {job.title} ({job.company})
                  </option>
                ))}
              </select>
            </div>

            {!replyText ? (
              <div className="rounded-xl border border-dashed border-white/15 bg-[#0b0b12] p-6 text-center text-sm text-slate-400">
                {t('reply.emptyReply')}
              </div>
            ) : (
              <div className="flex flex-col rounded-2xl border border-white/10 bg-[#0b0b12] p-4">
                <div className="mb-2.5 flex items-center justify-between">
                  <span className="inline-flex items-center gap-1.5 text-sm font-semibold text-white">
                    <Send className="h-4 w-4 text-violet-400" />
                    {t('reply.replyLabel')}
                  </span>
                  <button
                    type="button"
                    onClick={() => void handleCopy()}
                    className="inline-flex items-center gap-1 rounded-full border border-white/15 bg-white/5 px-3 py-1 text-xs font-medium text-slate-200 hover:bg-white/10"
                  >
                    {copied ? (
                      <>
                        <Check className="h-3.5 w-3.5 text-lime-400" />
                        <span>{t('reply.copied')}</span>
                      </>
                    ) : (
                      <>
                        <Copy className="h-3.5 w-3.5" />
                        <span>{t('reply.copy')}</span>
                      </>
                    )}
                  </button>
                </div>
                <textarea
                  rows={7}
                  aria-label={t('reply.replyLabel')}
                  value={replyText}
                  onChange={(e) => setReplyText(e.target.value)}
                  className="w-full flex-1 rounded-xl border border-white/10 bg-[#11111b] p-3 text-sm leading-relaxed text-slate-200 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
                />
              </div>
            )}
          </div>
        )}
      </div>

      {!isLoading && jobs.length > 0 && (
        <div className="glass-card rounded-2xl p-6 shadow-xl">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div>
              <h2 className="inline-flex items-center gap-2 text-lg font-semibold text-white">
                <FileText className="h-5 w-5 text-violet-400" />
                {t('reply.coverLetter.title')}
              </h2>
              <p className="mt-1 text-sm text-slate-400">
                {t('reply.coverLetter.subtitle')}
              </p>
            </div>

            {selectedJob && (
              <button
                type="button"
                disabled={isGeneratingCover}
                onClick={() => void handleGenerateCover()}
                className="inline-flex items-center gap-2 rounded-full bg-lime-400 px-4 py-2 text-xs font-bold text-slate-950 transition hover:bg-lime-300 disabled:opacity-60"
              >
                {isGeneratingCover ? (
                  <Loader2 className="h-4 w-4 animate-spin" />
                ) : (
                  <RefreshCw className="h-4 w-4" />
                )}
                <span>
                  {isGeneratingCover
                    ? t('reply.coverLetter.generating')
                    : hasCover
                      ? t('reply.coverLetter.regenerateButton')
                      : t('reply.coverLetter.generateButton')}
                </span>
              </button>
            )}
          </div>

          {coverError && (
            <div
              role="alert"
              className="mt-4 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300"
            >
              {coverError}
            </div>
          )}

          {removedTerms.length > 0 && (
            <div className="mt-4 rounded-xl border border-amber-400/30 bg-amber-400/10 px-4 py-3 text-sm text-amber-200">
              <span className="font-semibold">
                {t('reply.coverLetter.removedTermsTitle')}
              </span>{' '}
              <span>{removedTerms.join(', ')}</span>
            </div>
          )}

          {!hasCover ? (
            <div className="mt-5 rounded-xl border border-dashed border-white/15 bg-[#0b0b12] p-6 text-center text-sm text-slate-400">
              {t('reply.coverLetter.empty')}
            </div>
          ) : (
            <div className="mt-5 flex flex-col rounded-2xl border border-white/10 bg-[#0b0b12] p-4">
              <div className="mb-2.5 flex flex-wrap items-center justify-between gap-2">
                <label
                  htmlFor="coverLetterText"
                  className="text-sm font-semibold text-white"
                >
                  {t('reply.coverLetter.label')}
                </label>
                <div className="flex flex-wrap items-center gap-2">
                  {coverLanguageLabel && (
                    <span className="inline-flex items-center rounded-full bg-violet-500/15 px-2.5 py-0.5 text-[11px] font-semibold text-violet-300">
                      {t('reply.coverLetter.languageBadge', {
                        language: coverLanguageLabel,
                      })}
                    </span>
                  )}
                  <button
                    type="button"
                    onClick={() => void handleCopyCover()}
                    className="inline-flex items-center gap-1 rounded-full border border-white/15 bg-white/5 px-3 py-1 text-xs font-medium text-slate-200 hover:bg-white/10"
                  >
                    {coverCopied ? (
                      <>
                        <Check className="h-3.5 w-3.5 text-lime-400" />
                        <span>{t('reply.coverLetter.copied')}</span>
                      </>
                    ) : (
                      <>
                        <Copy className="h-3.5 w-3.5" />
                        <span>{t('reply.coverLetter.copy')}</span>
                      </>
                    )}
                  </button>
                  <button
                    type="button"
                    onClick={handleDownloadCover}
                    className="inline-flex items-center gap-1 rounded-full border border-white/15 bg-white/5 px-3 py-1 text-xs font-medium text-slate-200 hover:bg-white/10"
                  >
                    <Download className="h-3.5 w-3.5" />
                    <span>{t('reply.coverLetter.download')}</span>
                  </button>
                </div>
              </div>
              <textarea
                id="coverLetterText"
                rows={12}
                value={coverText}
                onChange={(e) => setCoverText(e.target.value)}
                className="w-full flex-1 rounded-xl border border-white/10 bg-[#11111b] p-3 text-sm leading-relaxed text-slate-200 focus:border-violet-500 focus:outline-none focus:ring-2 focus:ring-violet-500/30"
              />
            </div>
          )}

          <p className="mt-4 text-xs text-slate-400">
            {t('reply.coverLetter.noSendNote')}
          </p>
        </div>
      )}
    </div>
  );
}
