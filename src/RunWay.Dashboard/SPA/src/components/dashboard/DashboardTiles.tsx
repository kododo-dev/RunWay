import Box from '@mui/material/Box';
import { useTheme } from '@mui/material/styles';
import type { JobCounts, JobMetricsHistoryItem } from '../../context/JobMetricsContext';
import { stateColors } from '../../utils/jobStates';
import { jobCategories } from '../../utils/jobUtils';
import { useI18n } from '../../i18n/i18n';
import { StateIcon, WayLink, cardSx, mutedSx } from '../layout/states';
import Sparkline from './Sparkline';

export default function DashboardTiles({ counts, history }: { counts: JobCounts; history: JobMetricsHistoryItem[] }) {
  const { t, lang } = useI18n();
  const mode = useTheme().palette.mode;
  return (
    <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(min(150px, 100%), 1fr))', gap: 2 }}>
      {jobCategories(t).map(c => (
        <WayLink
          key={c.key}
          path={`jobs/category/${c.key}`}
          sx={{ ...cardSx, display: 'flex', flexDirection: 'column', gap: 1.5, p: 2.25, '&:hover': { borderColor: stateColors(mode, c.key).mark } }}
        >
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5 }}>
            <StateIcon state={c.key} />
            <Box component="span" sx={{ color: 'text.secondary', fontSize: '0.875rem', fontWeight: 500 }}>{c.label}</Box>
          </Box>
          <Box component="span" sx={{ fontSize: '2rem', fontWeight: 600, lineHeight: 1.1, fontVariantNumeric: 'tabular-nums', color: counts[c.key] > 0 ? stateColors(mode, c.key).text : 'text.secondary' }}>
            {counts[c.key].toLocaleString(lang)}
          </Box>
          {c.key === 'succeeded' || c.key === 'failed'
            ? <Box component="span" sx={{ ...mutedSx, minHeight: 34, display: 'flex', alignItems: 'flex-end' }}>{c.key === 'succeeded' ? t.tileSucceeded : counts.failed > 0 ? t.tileFailed : t.tileNoFailed}</Box>
            : <Sparkline values={history.map(h => h[c.key as 'pending'])} state={c.key} height={34} />}
        </WayLink>
      ))}
    </Box>
  );
}
