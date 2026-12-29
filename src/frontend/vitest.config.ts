import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

// Testes do frontend (ver TEST-PLAN.md na raiz do repo): lógica pura e
// componentes com API mockada, locators semânticos, sem sleep.
export default defineConfig({
  plugins: [react()],
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.{ts,tsx}'],
  },
});
