import { useCallback } from 'react';
import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import { LoadingRows, Section } from '@kododo-dev/way-shell';
import { useApi } from '../api/api';
import DashboardTiles from '../components/dashboard/DashboardTiles';
import { RunningRow } from '../components/jobs/JobLists';
import { UpNext } from '../components/jobs/PendingParts';
import { usePolled } from '../utils/usePolled';
import Page from '../components/layout/Page';
import { LoadFailed, Nothing } from '../components/layout/parts';
import { JobName, MoreLink, ServerDot, StateBanner, StateIcon, WayLink, mutedSx } from '../components/layout/states';
import { useJobMetrics } from '../context/JobMetricsContext';
import { useRunners } from '../context/RunnersContext';
import { splitError } from '../utils/jobStates';
import { formatRelativeTime } from '../utils/jobUtils';
import { usePage, type Page as ListPage } from '../utils/usePage';
import { useI18n } from '../i18n/i18n';

const SHOWN = 4;

export default function DashboardPage() {
  const api = useApi();
  const { history, ...counts } = useJobMetrics();
  const { runners, loaded } = useRunners();
  const { t } = useI18n();
  const running = usePage(useCallback(() => api.fetchJobs('Running'), [api]));
  const failed = usePage(useCallback(() => api.fetchJobs('Failed'), [api]));
  const summary = usePolled(useCallback(() => api.fetchPendingSummary(), [api]));
  const offline = runners.filter(r => r.status === 'Offline');
  return (
    <Page title={t.dashboard}>
      {loaded && runners.length === 0 && <StateBanner state="failed" title={t.noRunners} text={t.noRunnersText} />}
      {offline.map(r => (
        <WayLink key={r.id} path={`runners/${r.id}`}>
          <StateBanner state="failed" title={t.serverOffline(r.name)} text={`${t.lastSeen}: ${formatRelativeTime(r.lastSeenAt, t)}`} />
        </WayLink>
      ))}
      <DashboardTiles counts={counts} history={history} />
      <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(min(400px, 100%), 1fr))', gap: 2, alignItems: 'start' }}>
        <Stack spacing={2} sx={{ minWidth: 0 }}>
          <Section title={t.runningNow} actions={<MoreLink path="jobs/category/running" />} flush>
            <Loaded list={running} empty={t.noActiveJobs}>{items => items.slice(0, SHOWN).map(j => <RunningRow key={j.id} job={j} />)}</Loaded>
          </Section>
          <Section title={t.upNext} actions={<MoreLink path="jobs/category/pending" />} flush>
            {!summary.data
              ? summary.failed ? <Box sx={{ p: 2 }}><LoadFailed text={t.listFetchError} onRetry={summary.refresh} /></Box> : <LoadingRows rows={2} />
              : summary.data.total === 0 ? <Nothing>{t.noPending}</Nothing> : <UpNext summary={summary.data} />}
          </Section>
        </Stack>
        <Stack spacing={2} sx={{ minWidth: 0 }}>
          <Section title={t.needsAttention} actions={<MoreLink path="jobs/category/failed" />} flush>
            <Loaded list={failed} empty={t.noFailedText}>{items => items.slice(0, SHOWN).map(j => (
              <WayLink key={j.id} path={`jobs/${j.id}`} sx={{ display: 'flex', gap: 1.5, px: 2.5, py: 1.5, '&:not(:last-child)': { borderBottom: 1, borderColor: 'divider' }, '&:hover': { bgcolor: 'action.hover' } }}>
                <StateIcon state="failed" size={32} />
                <Box sx={{ minWidth: 0, overflowWrap: 'anywhere' }}>
                  <JobName title={j.type.fullName}>{j.type.name}</JobName>
                  {j.error && <Box sx={{ fontSize: '0.8125rem' }}>{splitError(j.error).message}</Box>}
                  <Box sx={mutedSx}>#{j.id}, {formatRelativeTime(j.modifiedAt, t)}</Box>
                </Box>
              </WayLink>
            ))}</Loaded>
          </Section>
          <Section title={t.runners} actions={<MoreLink path="runners" />} flush>
            {!loaded ? <LoadingRows rows={2} /> : runners.length === 0 ? <Nothing>{t.noRunners}</Nothing> : runners.map(r => (
              <WayLink key={r.id} path={`runners/${r.id}`} sx={{ display: 'flex', alignItems: 'center', gap: 1.75, px: 2.5, py: 1.25, '&:hover': { bgcolor: 'action.hover' } }}>
                <ServerDot online={r.status === 'Online'} />
                <Box sx={{ flex: 1, minWidth: 0 }}><JobName>{r.name}</JobName></Box>
                <Box component="span" sx={mutedSx}>{r.status === 'Online' ? t.online : formatRelativeTime(r.lastSeenAt, t)}</Box>
              </WayLink>
            ))}
          </Section>
        </Stack>
      </Box>
    </Page>
  );
}

function Loaded<T>({ list, empty, children }: { list: ListPage<T>; empty: string; children: (items: T[]) => React.ReactNode }) {
  const { t } = useI18n();
  if (!list.items) return list.failed ? <Box sx={{ p: 2 }}><LoadFailed text={t.listFetchError} onRetry={list.refresh} /></Box> : <LoadingRows rows={2} />;
  return list.items.length === 0 ? <Nothing>{empty}</Nothing> : children(list.items);
}
