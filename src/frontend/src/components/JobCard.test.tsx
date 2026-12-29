import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../i18n';
import { JobCard, type JobCardProps } from './JobCard';

afterEach(() => cleanup());

function props(overrides: Partial<JobCardProps> = {}): JobCardProps {
  return {
    job: {
      id: 7,
      title: 'Senior .NET Developer',
      company: 'Acme',
      url: 'https://example.com/jobs/7',
      description: 'Descrição completa',
      fitScore: 87,
      analysisStatus: 'UpToDate',
      userProfileId: 5,
      userProfileName: 'Alex Example',
      fitAnalysis: null,
      createdAt: '2026-12-27T12:00:00Z',
      pipelineStatus: 'Nova',
      sourceMailbox: 'Gmail',
      sourcePlatform: 'LinkedIn',
      sourceSubject: 'Alerta de vaga',
      workModel: 'Remoto',
      triageVerdict: 'Elegível',
    },
    tab: 'analysis',
    isDownloadingGuide: false,
    isGeneratingGapQuestions: false,
    isAtsBusy: false,
    preview: null,
    milestones: [],
    selectedMilestoneIds: [],
    newMilestoneTitle: '',
    newMilestoneDesc: '',
    newMilestoneTags: '',
    isAddingMilestone: false,
    onTabChange: vi.fn(),
    onPipelineStatusChange: vi.fn(),
    onDownloadGuidePdf: vi.fn(),
    onGenerateGapQuestions: vi.fn(),
    onPreviewAts: vi.fn(),
    onDownloadAts: vi.fn(),
    onToggleMilestone: vi.fn(),
    onNewMilestoneTitleChange: vi.fn(),
    onNewMilestoneDescChange: vi.fn(),
    onNewMilestoneTagsChange: vi.fn(),
    onAddMilestone: vi.fn(),
    ...overrides,
  };
}

describe('JobCard', () => {
  it('mostra origem, link público e aviso do card', () => {
    render(<JobCard {...props({ notice: 'Funil atualizado para Candidatado.' })} />);

    expect(screen.getByRole('heading', { name: 'Senior .NET Developer' })).toBeTruthy();
    expect(screen.getByText(/Gmail · LinkedIn/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Abrir anúncio público' }).getAttribute('href'))
      .toBe('https://example.com/jobs/7');
    expect(screen.getByRole('status').textContent).toContain('Funil atualizado');
  });

  it('trocar o funil e a aba chama os callbacks com o id da vaga', async () => {
    const user = userEvent.setup();
    const p = props();
    render(<JobCard {...p} />);

    await user.selectOptions(screen.getByRole('combobox', { name: 'Funil' }), 'Candidatado');
    expect(p.onPipelineStatusChange).toHaveBeenCalledWith(7, 'Candidatado');

    await user.click(screen.getByRole('tab', { name: /ATS/ }));
    expect(p.onTabChange).toHaveBeenCalledWith(7, 'ats');
  });
});
