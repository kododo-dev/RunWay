import { useParams } from 'react-router-dom';
import Box from '@mui/material/Box';
import { useTheme } from '@mui/material/styles';
import { WayMenu, WayMenuItem } from '@kododo-dev/way-shell';
import { useJobMetrics } from '../../context/JobMetricsContext';
import { useRunners } from '../../context/RunnersContext';
import { useRecurrences } from '../../context/RecurrencesContext';
import { jobCategories } from '../../utils/jobUtils';
import { stateColors, type JobState } from '../../utils/jobStates';
import { useI18n } from '../../i18n/i18n';

// Paths are from the dashboard's root.
export default function SideMenu() {
  const { t, lang } = useI18n();
  const counts = useJobMetrics();
  const { onlineCount } = useRunners();
  const { totalCount } = useRecurrences();
  const path = useParams()['*'] ?? '';

  const mode = useTheme().palette.mode;
  const items: { path: string; label: string; count: number; state?: JobState }[] = [
    { path: '', label: t.dashboard, count: 0 },
    ...jobCategories(t).map(c => ({ path: `jobs/category/${c.key}`, label: c.label, count: counts[c.key], state: c.key })),
    { path: 'recurrences', label: t.recurrences, count: totalCount },
    { path: 'runners', label: t.runners, count: onlineCount },
  ];

  return (
    <WayMenu>
      {items.map(i => (
        <WayMenuItem
          key={i.path}
          path={i.path}
          label={i.label}
          selected={i.path ? path === i.path || path.startsWith(`${i.path}/`) : path === '' || path === 'dashboard'}
          end={i.count > 0 && (
            <Box
              component="span"
              sx={{
                px: 1, borderRadius: '6px', fontSize: '0.8125rem', fontWeight: 500, fontVariantNumeric: 'tabular-nums',
                bgcolor: i.state ? stateColors(mode, i.state).soft : 'action.hover', color: i.state ? stateColors(mode, i.state).text : 'text.secondary',
              }}
            >
              {i.count.toLocaleString(lang)}
            </Box>
          )}
        />
      ))}
    </WayMenu>
  );
}
