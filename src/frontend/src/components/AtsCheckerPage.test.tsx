import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n from '../i18n';
import { AtsCheckerPage } from './AtsCheckerPage';
import * as api from '../services/api';
import type { AtsCheckerReport, JobOfferResponse } from '../types/api';

vi.mock('../services/api', () => ({
  auditAtsPdf: vi.fn(),
  getJobs: vi.fn(),
}));

function job(): JobOfferResponse {
  return {
    id: 42,
    title: 'Senior .NET Developer',
    company: 'Acme',
    url: null,
    description: 'Vaga fictícia',
    fitScore: 87,
    analysisStatus: 'UpToDate',
    userProfileId: 5,
    fitAnalysis: null,
    createdAt: '2026-12-30T12:00:00Z',
    pipelineStatus: 'Nova',
  };
}

function report(): AtsCheckerReport {
  return {
    score: 82,
    pageCount: 2,
    wordCount: 913,
    fileSizeBytes: 184320,
    jobId: 42,
    keywords: { total: 12, present: 9, missing: ['Kafka'] },
    checks: [
      {
        code: 'extractable_text',
        status: 'pass',
        heuristic: false,
        evidence: { words: 913, pagesWithText: 2 },
        items: [],
      },
      {
        code: 'layout_columns',
        status: 'warn',
        heuristic: true,
        evidence: { pagesWithColumns: 1, pages: 2 },
        items: [],
      },
      {
        code: 'contact_phone',
        status: 'fail',
        heuristic: false,
        evidence: { phones: 0 },
        items: [],
      },
      {
        code: 'keywords',
        status: 'warn',
        heuristic: false,
        evidence: { total: 12, present: 9, missing: 3, coveragePercent: 75 },
        items: ['Kafka'],
      },
    ],
    generatedAt: '2026-12-30T15:00:00Z',
  };
}

afterEach(async () => {
  cleanup();
  await i18n.changeLanguage('pt-BR');
});

beforeEach(() => {
  vi.clearAllMocks();
  vi.mocked(api.getJobs).mockResolvedValue([job()]);
  vi.mocked(api.auditAtsPdf).mockResolvedValue(report());
});

describe('AtsCheckerPage', () => {
  it('audita PDF com vaga e mostra score, grupos, heurística e keyword ausente', async () => {
    const user = userEvent.setup();
    render(<AtsCheckerPage />);

    // Aviso de não persistência visível antes do upload.
    expect(screen.getByText(/não é salvo em disco nem no banco/)).toBeTruthy();

    const file = new File(['%PDF-1.4 teste'], 'curriculo.pdf', {
      type: 'application/pdf',
    });
    await user.upload(screen.getByLabelText('Arquivo PDF do currículo'), file);
    await user.selectOptions(
      await screen.findByRole('combobox', {
        name: 'Comparar keywords com uma vaga (opcional)',
      }),
      '42',
    );
    await user.click(screen.getByRole('button', { name: 'Auditar currículo' }));

    expect(api.auditAtsPdf).toHaveBeenCalledWith(file, 42);
    expect(await screen.findByText('82 de 100')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Precisa corrigir (1)' })).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Atenção (2)' })).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Aprovado (1)' })).toBeTruthy();
    expect(screen.getByText('Telefone de contato')).toBeTruthy();
    expect(screen.getByText('Heurística de layout')).toBeTruthy();
    expect(screen.getByText('9 de 12 termos da vaga presentes no PDF')).toBeTruthy();
    // Kafka aparece na lista de ausentes e nos detalhes do check.
    expect(screen.getAllByText('Kafka').length).toBeGreaterThanOrEqual(2);
  });

  it('traduz erro do backend pelo code estável', async () => {
    const user = userEvent.setup();
    vi.mocked(api.auditAtsPdf).mockRejectedValue(
      Object.assign(new Error('not a pdf'), { code: 'not_a_pdf' }),
    );
    render(<AtsCheckerPage />);

    const file = new File(['texto'], 'curriculo.pdf', { type: 'application/pdf' });
    await user.upload(screen.getByLabelText('Arquivo PDF do currículo'), file);
    await user.click(screen.getByRole('button', { name: 'Auditar currículo' }));

    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(screen.getByText('O arquivo não é um PDF válido.')).toBeTruthy();
    expect(screen.queryByText(/de 100/)).toBeNull();
  });

  it('rejeita arquivo não-PDF no cliente sem chamar a API', async () => {
    // applyAccept desligado: simula arrastar um não-PDF (o picker filtra,
    // o drag-and-drop não) — a validação do componente precisa segurar.
    const user = userEvent.setup({ applyAccept: false });
    render(<AtsCheckerPage />);

    const file = new File(['texto'], 'curriculo.txt', { type: 'text/plain' });
    await user.upload(screen.getByLabelText('Arquivo PDF do currículo'), file);

    expect(await screen.findByText('O arquivo não é um PDF válido.')).toBeTruthy();
    expect(api.auditAtsPdf).not.toHaveBeenCalled();
  });

  it('renderiza em inglês com os mesmos checks traduzidos', async () => {
    await i18n.changeLanguage('en-US');
    const user = userEvent.setup();
    render(<AtsCheckerPage />);

    expect(
      screen.getByRole('heading', { name: 'ATS Checker — PDF audit' }),
    ).toBeTruthy();
    const file = new File(['%PDF-1.4 test'], 'resume.pdf', {
      type: 'application/pdf',
    });
    await user.upload(screen.getByLabelText('Résumé PDF file'), file);
    await user.click(screen.getByRole('button', { name: 'Audit résumé' }));

    expect(await screen.findByText('82 out of 100')).toBeTruthy();
    expect(screen.getByText('Contact phone')).toBeTruthy();
    expect(screen.getByText('Layout heuristic')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Needs fixing (1)' })).toBeTruthy();
  });
});
