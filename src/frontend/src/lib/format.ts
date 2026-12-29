// CreatedAt é gravado em UTC e serializado sem sufixo de fuso; sem o 'Z'
// o navegador interpretaria como horário local e mostraria 3h a mais.
export function formatLogTimestamp(value: string, language: string): string {
  const normalized = /[zZ]|[+-]\d{2}:?\d{2}$/.test(value) ? value : `${value}Z`;
  const date = new Date(normalized);
  if (Number.isNaN(date.getTime())) return value;
  return new Intl.DateTimeFormat(language, {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  }).format(date);
}
