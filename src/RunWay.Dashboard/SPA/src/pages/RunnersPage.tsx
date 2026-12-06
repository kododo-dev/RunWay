import { useEffect, useState } from 'react';
import Box from '@mui/material/Box';
import { EmptyState, Section } from '@kododo-dev/way-shell';
import { useApi } from '../api/api';
import type { Runner, RunnerDetails } from '../api/api.model';
import Page from '../components/layout/Page';
import { LoadingCards } from '../components/layout/parts';
import { JobName, Ring, ServerDot, ServerTag, StateTag, WayLink, cardSx, gridSx, mutedSx, useStateColors } from '../components/layout/states';
import { useRunners } from '../context/RunnersContext';
import { formatRelativeTime } from '../utils/jobUtils';
import { useI18n } from '../i18n/i18n';

const SHOWN_JOBS = 5;

export default function RunnersPage() {
  const { runners, loaded } = useRunners();
  const { t } = useI18n();
  const online = runners.filter(r => r.status === 'Online').length;
  return (
    <Page title={t.runners}>
      {!loaded && <LoadingCards />}
      {loaded && runners.length === 0 && <Section flush><EmptyState title={t.noRunners} text={t.noRunnersText} /></Section>}
      {runners.length > 0 && (
        <>
          <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1 }}>
            {online > 0 && <StateTag state="succeeded">{t.online}: {online}</StateTag>}
            {online < runners.length && <StateTag state="failed">{t.offline}: {runners.length - online}</StateTag>}
          </Box>
          <Box sx={gridSx(300)}>{runners.map(r => <RunnerCard key={r.id} runner={r} />)}</Box>
        </>
      )}
    </Page>
  );
}

function RunnerCard({ runner }: { runner: Runner }) {
  const api = useApi();
  const { t } = useI18n();
  const colors = useStateColors('running');
  const bad = useStateColors('failed');
  const [details, setDetails] = useState<RunnerDetails | null>(null);
  const online = runner.status === 'Online';

  // Refetched whenever the list brings a new runner object, so as often as the list.
  useEffect(() => {
    let mounted = true;
    if (online) api.fetchRunner(runner.id).then(d => { if (mounted) setDetails(d); }, () => { /* the last ones stay */ });
    return () => { mounted = false; };
  }, [api, runner, online]);

  const facts = [[t.lastSeen, formatRelativeTime(runner.lastSeenAt, t)], [t.categoryRunning, online ? details?.jobs.length ?? '' : 0]] as const;
  return (
    <Box sx={{ ...cardSx, p: 2.5, display: 'flex', flexDirection: 'column', gap: 1.75 }}>
      <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.75 }}>
        <ServerDot online={online} />
        <WayLink path={`runners/${runner.id}`} sx={{ flex: 1, minWidth: 0, '&:hover': { textDecoration: 'underline' } }}><JobName size="1rem">{runner.name}</JobName></WayLink>
        <ServerTag online={online} />
      </Box>
      <Box component="dl" sx={{ m: 0, display: 'flex', gap: 1.5 }}>
        {facts.map(([name, value]) => (
          <Box key={name} sx={{ flex: 1 }}>
            <Box component="dt" sx={mutedSx}>{name}</Box>
            <Box component="dd" sx={{ m: 0, minHeight: 21, fontSize: '0.875rem', fontWeight: 500, fontVariantNumeric: 'tabular-nums' }}>{value}</Box>
          </Box>
        ))}
      </Box>
      {online ? details?.jobs.slice(0, SHOWN_JOBS).map(j => (
        <WayLink key={j.id} path={`jobs/${j.id}`} sx={{ display: 'flex', alignItems: 'center', gap: 1.25, px: 1.5, py: 1, minHeight: 44, boxSizing: 'border-box', borderRadius: '8px', bgcolor: colors.soft, color: colors.text, fontSize: '0.875rem', '&:hover': { textDecoration: 'underline' } }}>
          <Ring size={18} />
          <Box component="span" title={j.type.fullName} sx={{ flex: 1, minWidth: 0, fontWeight: 500, overflowWrap: 'anywhere' }}>{j.type.name}</Box>
          <Box component="span" sx={{ fontSize: '0.8125rem' }}>#{j.id}</Box>
        </WayLink>
      )) : (
        <Box sx={{ bgcolor: bad.soft, borderRadius: '8px', px: 1.75, py: 1.5, fontSize: '0.8125rem' }}>{t.checkServer}</Box>
      )}
    </Box>
  );
}
