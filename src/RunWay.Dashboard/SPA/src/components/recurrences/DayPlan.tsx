import Box from '@mui/material/Box';
import { useTheme } from '@mui/material/styles';
import { startOfDay, useNow } from '../../utils/time';
import { stateColors } from '../../utils/jobStates';
import { useI18n } from '../../i18n/i18n';
import { mutedSx } from '../layout/states';

const MINUTES = 1440;

// `runs` are minutes from the viewer's midnight.
export default function DayPlan({ runs }: { runs: number[] }) {
  const { t } = useI18n();
  const now = useNow(30000);
  const { palette } = useTheme();
  const minute = (now - startOfDay(now)) / 60000;
  const width = runs.length > 60 ? 2 : runs.length > 30 ? 4 : 7;
  // One path for all runs: a rule may run every minute, 1440 times a day.
  const path = (from: number[]) => from.map(m => `M${m} 4h${width}v16h-${width}z`).join('');
  if (runs.length === 0)
    return (
      <Box>
        <Box sx={{ ...mutedSx, height: 24, borderRadius: '6px', bgcolor: 'action.hover', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>{t.notToday}</Box>
        <Box sx={{ height: 22 }} />
      </Box>
    );
  return (
    <Box role="img" aria-label={t.runsToday(runs.length)}>
      <Box component="svg" aria-hidden viewBox={`0 0 ${MINUTES} 24`} preserveAspectRatio="none" sx={{ display: 'block', width: '100%', height: 24, borderRadius: '6px', bgcolor: 'action.hover' }}>
        <path d={path(runs.filter(m => m < minute))} fill={palette.text.secondary} fillOpacity={0.6} />
        <path d={path(runs.filter(m => m >= minute))} fill={stateColors(palette.mode, 'pending').mark} />
        <line x1={minute} x2={minute} y1={0} y2={24} stroke={palette.primary.main} strokeWidth={2} vectorEffect="non-scaling-stroke" />
      </Box>
      <Box aria-hidden sx={{ ...mutedSx, fontSize: '0.75rem', mt: 0.5, lineHeight: '18px', display: 'flex', justifyContent: 'space-between' }}>
        {['00', '06', '12', '18', '24'].map(h => <span key={h}>{h}</span>)}
      </Box>
    </Box>
  );
}

export function DayPlanLegend() {
  const { t } = useI18n();
  const { palette } = useTheme();
  const items = [
    { name: t.planPast, color: palette.text.secondary, width: 10, opacity: 0.6 },
    { name: t.planFuture, color: stateColors(palette.mode, 'pending').mark, width: 10, opacity: 1 },
    { name: t.planNow, color: palette.primary.main, width: 2, opacity: 1 },
  ];
  return (
    <Box sx={{ ...mutedSx, display: 'flex', flexWrap: 'wrap', gap: 2 }}>
      {items.map(i => (
        <Box key={i.name} sx={{ display: 'flex', alignItems: 'center', gap: 0.75 }}>
          <Box aria-hidden sx={{ width: i.width, height: 12, borderRadius: '2px', bgcolor: i.color, opacity: i.opacity }} />{i.name}
        </Box>
      ))}
    </Box>
  );
}
