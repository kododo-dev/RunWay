import type { MouseEvent, ReactNode } from 'react';
import Box from '@mui/material/Box';
import Link from '@mui/material/Link';
import Typography from '@mui/material/Typography';
import { keyframes } from '@mui/material/styles';
import { useTheme, type SxProps } from '@mui/material/styles';
import { useShell } from '@kododo-dev/way-shell';
import { stateColors, stateIcons, type JobState } from '../../utils/jobStates';
import { stateName } from '../../utils/jobUtils';
import { useWayNavigate } from '../../utils/useWayNavigate';
import { useI18n } from '../../i18n/i18n';

// eslint-disable-next-line react-refresh/only-export-components
export const useStateColors = (state: JobState) => stateColors(useTheme().palette.mode, state);

// eslint-disable-next-line react-refresh/only-export-components
export const cardSx = { bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: '10px', minWidth: 0 } as const;
// eslint-disable-next-line react-refresh/only-export-components
export const gridSx = (min: number) => ({ display: 'grid', gridTemplateColumns: `repeat(auto-fill, minmax(min(${min}px, 100%), 1fr))`, gap: 2 });
// eslint-disable-next-line react-refresh/only-export-components
export const mutedSx = { color: 'text.secondary', fontSize: '0.8125rem', fontVariantNumeric: 'tabular-nums' } as const;

export function WayLink({ path, children, sx, label }: { path: string; children: ReactNode; sx?: SxProps; label?: string }) {
  const { href, wayId } = useShell();
  const navigate = useWayNavigate();
  return (
    <Link
      href={href(wayId, path) ?? undefined}
      underline="none"
      color="inherit"
      aria-label={label}
      title={label}
      onClick={(e: MouseEvent) => {
        if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
        e.preventDefault();
        navigate(path);
      }}
      sx={{ '&:focus-visible': { outline: '2px solid', outlineColor: 'primary.main', outlineOffset: '2px' }, ...(sx as object) }}
    >
      {children}
    </Link>
  );
}

export function LinkCard({ path, children }: { path: string; children: ReactNode }) {
  return (
    <WayLink path={path} sx={{ ...cardSx, display: 'flex', flexDirection: 'column', gap: 2, p: 2.5, '&:hover': { borderColor: 'text.secondary' } }}>
      {children}
    </WayLink>
  );
}

export function MoreLink({ path }: { path: string }) {
  const { t } = useI18n();
  return <WayLink path={path} sx={{ color: 'primary.main', fontSize: '0.875rem', fontWeight: 500, py: 0.5, '&:hover': { textDecoration: 'underline' } }}>{t.all}</WayLink>;
}

export function StateIcon({ state, size = 36, round = false }: { state: JobState; size?: number; round?: boolean }) {
  const { text, soft } = useStateColors(state);
  const Icon = stateIcons[state];
  return (
    <Box aria-hidden sx={{ width: size, height: size, flexShrink: 0, borderRadius: round ? '50%' : size > 32 ? '10px' : '8px', bgcolor: soft, color: text, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      <Icon sx={{ fontSize: Math.round(size * 0.55) }} />
    </Box>
  );
}

export function StateTag({ state, children }: { state: JobState; children?: ReactNode }) {
  const { text, soft } = useStateColors(state);
  const { t } = useI18n();
  const Icon = stateIcons[state];
  return (
    <Box component="span" sx={{ display: 'inline-flex', alignItems: 'center', gap: 0.75, px: 1, py: 0.35, borderRadius: '6px', flexShrink: 0, whiteSpace: 'nowrap', bgcolor: soft, color: text, fontSize: '0.8125rem', fontWeight: 500 }}>
      <Icon aria-hidden sx={{ fontSize: 16 }} />
      {children ?? stateName(state, t)}
    </Box>
  );
}

const spin = keyframes({ to: { transform: 'rotate(360deg)' } });

export function Ring({ size = 40 }: { size?: number }) {
  const { mark } = useStateColors('running');
  return (
    <Box
      aria-hidden
      sx={{
        width: size, height: size, flexShrink: 0, boxSizing: 'border-box', borderRadius: '50%', border: 3, borderColor: 'divider',
        borderTopColor: mark, borderRightColor: mark, animation: `${spin} 1.6s linear infinite`,
        '@media (prefers-reduced-motion: reduce)': { animation: 'none' },
      }}
    />
  );
}

// At most 12 failed tries are drawn.
export function Tries({ failed, next }: { failed: number; next?: JobState }) {
  const mode = useTheme().palette.mode;
  const states: JobState[] = [...Array<JobState>(Math.min(failed, 12)).fill('failed'), ...(next ? [next] : [])];
  return (
    <Box aria-hidden sx={{ display: 'flex', gap: 0.5, flexWrap: 'wrap' }}>
      {states.map((s, i) => <Box key={i} sx={{ width: 18, height: 6, borderRadius: '3px', bgcolor: stateColors(mode, s).mark }} />)}
    </Box>
  );
}

export function StateBanner({ state, title, text, action }: { state: JobState; title: ReactNode; text?: ReactNode; action?: ReactNode }) {
  const colors = useStateColors(state);
  const Icon = stateIcons[state];
  return (
    <Box sx={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 2, p: 2.5, borderRadius: '10px', bgcolor: colors.soft }}>
      {state === 'running' ? <Ring size={44} /> : (
        <Box aria-hidden sx={{ width: 44, height: 44, flexShrink: 0, borderRadius: '12px', bgcolor: 'background.paper', color: colors.text, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
          <Icon />
        </Box>
      )}
      <Box sx={{ flex: '1 1 200px', minWidth: 0, overflowWrap: 'anywhere' }}>
        <Typography sx={{ fontSize: '1.125rem', fontWeight: 600, color: colors.text, fontVariantNumeric: 'tabular-nums' }}>{title}</Typography>
        {text && <Typography sx={{ fontSize: '0.875rem' }}>{text}</Typography>}
      </Box>
      {action}
    </Box>
  );
}

export function ServerDot({ online }: { online: boolean }) {
  const { mark, soft } = useStateColors(online ? 'succeeded' : 'failed');
  return <Box aria-hidden sx={{ width: 10, height: 10, flexShrink: 0, borderRadius: '50%', bgcolor: mark, boxShadow: `0 0 0 4px ${soft}` }} />;
}

export function ServerTag({ online }: { online: boolean }) {
  const { t } = useI18n();
  return <StateTag state={online ? 'succeeded' : 'failed'}>{online ? t.online : t.offline}</StateTag>;
}

export function JobName({ children, title, size = '0.875rem' }: { children: ReactNode; title?: string; size?: string }) {
  return <Box component="span" title={title} sx={{ display: 'block', fontSize: size, fontWeight: 600, overflowWrap: 'anywhere' }}>{children}</Box>;
}
