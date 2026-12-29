import { useEffect, useState } from 'react';
import { BookOpen, ExternalLink, Loader2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { getStudyPlan, updateStudyTopicStatus } from '../services/api';
import type { StudyTopic, StudyTopicStatus } from '../types/api';

const STATUSES: StudyTopicStatus[] = ['NaoIniciado', 'Estudando', 'Atestado'];

/**
 * Card "Plano de Estudos" dentro da Preparação: gaps por tecnologia com
 * links, status manual e progresso das perguntas vinculadas. Marcar um
 * tópico não escreve em perfil/currículo; a ponte segue sendo a promoção
 * explícita das respostas.
 */
export function StudyPlanCard() {
  const { t } = useTranslation();
  const [topics, setTopics] = useState<StudyTopic[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const loaded = await getStudyPlan();
        if (!cancelled) setTopics(loaded);
      } catch (err) {
        if (!cancelled) {
          setError(err instanceof Error ? err.message : t('prep.studyPlan.errors.loadFailed'));
        }
      } finally {
        if (!cancelled) setIsLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const handleStatusChange = async (topic: StudyTopic, status: StudyTopicStatus) => {
    setBusyId(topic.id);
    setError(null);
    try {
      const updated = await updateStudyTopicStatus(topic.id, status);
      setTopics((prev) => prev.map((item) => (item.id === updated.id ? updated : item)));
    } catch (err) {
      setError(err instanceof Error ? err.message : t('prep.studyPlan.errors.saveFailed'));
    } finally {
      setBusyId(null);
    }
  };

  return (
    <section className="glass-card rounded-2xl p-6 shadow-xl">
      <h3 className="flex items-center gap-2 text-base font-semibold text-white">
        <BookOpen className="h-5 w-5 text-lime-400" />
        {t('prep.studyPlan.title')}
      </h3>
      <p className="mt-1 text-sm text-slate-400">{t('prep.studyPlan.subtitle')}</p>

      {error && (
        <div
          role="alert"
          className="mt-4 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300"
        >
          {error}
        </div>
      )}

      {isLoading ? (
        <div role="status" className="mt-4 flex items-center gap-2 text-sm text-slate-400">
          <Loader2 className="h-4 w-4 animate-spin text-violet-400" />
          <span>{t('prep.studyPlan.loading')}</span>
        </div>
      ) : topics.length === 0 ? (
        <p className="mt-4 text-sm text-slate-400">{t('prep.studyPlan.emptyState')}</p>
      ) : (
        <div className="mt-4 grid gap-3 md:grid-cols-2">
          {topics.map((topic) => (
            <article
              key={topic.id}
              className="rounded-xl border border-white/10 bg-white/5 px-4 py-3"
            >
              <div className="flex flex-wrap items-start justify-between gap-2">
                <h4 className="text-sm font-semibold text-white">{topic.title}</h4>
                <label className="flex items-center gap-2 text-[11px] text-slate-400">
                  <span className="sr-only">
                    {t('prep.studyPlan.statusLabel', { title: topic.title })}
                  </span>
                  <select
                    aria-label={t('prep.studyPlan.statusLabel', { title: topic.title })}
                    value={topic.status}
                    disabled={busyId === topic.id}
                    onChange={(e) =>
                      void handleStatusChange(topic, e.target.value as StudyTopicStatus)
                    }
                    className="rounded-full border border-white/10 bg-[#0b0b12] px-2.5 py-1 text-[11px] font-semibold text-slate-200 focus:border-violet-500 focus:outline-none disabled:opacity-60"
                  >
                    {STATUSES.map((status) => (
                      <option key={status} value={status}>
                        {t(`prep.studyPlan.status.${status}`)}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
              <p className="mt-1 text-sm text-slate-300">{topic.gapDescription}</p>

              {topic.resources.length > 0 && (
                <ul className="mt-2 space-y-1">
                  {topic.resources.map((resource) => (
                    <li key={resource.id}>
                      <a
                        href={resource.url}
                        target="_blank"
                        rel="noopener noreferrer"
                        className="inline-flex items-center gap-1 text-xs font-medium text-violet-300 transition hover:text-violet-200"
                      >
                        <ExternalLink className="h-3 w-3 shrink-0" />
                        <span>{resource.title}</span>
                      </a>
                    </li>
                  ))}
                </ul>
              )}

              <div className="mt-3">
                {topic.questionsTotal > 0 ? (
                  <>
                    <p className="text-[11px] text-slate-400">
                      {t('prep.studyPlan.questionsSummary', {
                        answered: topic.questionsAnswered,
                        total: topic.questionsTotal,
                        evaluated: topic.questionsEvaluated,
                        percent: topic.progressPercent,
                      })}
                    </p>
                    <div
                      role="progressbar"
                      aria-label={t('prep.studyPlan.progressLabel', { title: topic.title })}
                      aria-valuemin={0}
                      aria-valuemax={100}
                      aria-valuenow={topic.progressPercent}
                      className="mt-1 h-1.5 overflow-hidden rounded-full bg-white/10"
                    >
                      <div
                        className="h-full rounded-full bg-lime-400 transition-all"
                        style={{ width: `${topic.progressPercent}%` }}
                      />
                    </div>
                  </>
                ) : (
                  <p className="text-[11px] text-slate-500">
                    {t('prep.studyPlan.noQuestions')}
                  </p>
                )}
              </div>
            </article>
          ))}
        </div>
      )}
    </section>
  );
}
