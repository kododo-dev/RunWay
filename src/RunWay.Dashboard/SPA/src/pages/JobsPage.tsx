import { useCallback, useEffect, useRef, useState } from 'react';
import { useParams } from 'react-router-dom';
import Box from '@mui/material/Box';
import { useTheme } from '@mui/material/styles';
import { useApi } from '../api/api';
import type { JobCategory, JobListItem } from '../api/api.model';
import { FailedJobs, NoJobs, RetryingJobs, RunningJobs, SucceededJobs } from '../components/jobs/JobLists';
import { LayoutSwitch, NextHour, PendingByType, PendingJobs } from '../components/jobs/PendingParts';
import { usePolled } from '../utils/usePolled';
import Page from '../components/layout/Page';
import { LoadFailed, LoadingCards, Pager } from '../components/layout/parts';
import { StateIcon, WayLink, cardSx, mutedSx, useStateColors } from '../components/layout/states';
import { useJobMetrics } from '../context/JobMetricsContext';
import { categoryState, stateColors, type JobState } from '../utils/jobStates';
import { jobCategories } from '../utils/jobUtils';
import { usePage } from '../utils/usePage';
import { useI18n } from '../i18n/i18n';

const categories: Record<string, JobCategory> = {
  pending: 'Pending', running: 'Running', retrying: 'Retrying', succeeded: 'Succeeded', failed: 'Failed',
};

export default function JobsPage() {
  const category = categories[useParams<{ category: string }>().category ?? ''];
  return category ? <Jobs key={category} category={category} /> : null;
}

function Jobs({ category }: { category: JobCategory }) {
  const api = useApi();
  const { t } = useI18n();
  const jobs = usePage(useCallback((page: number) => api.fetchJobs(category, page), [api, category]));
  const titles: Record<JobCategory, string> = {
    Pending: t.pendingJobs, Running: t.runningJobs, Retrying: t.retryingJobs, Succeeded: t.succeededJobs, Failed: t.failedJobs,
  };
  const empty: Record<JobCategory, [string, string]> = {
    Pending: [t.noPending, t.noJobsText], Running: [t.noRunning, t.noRunningText], Retrying: [t.noRetrying, t.noJobsText],
    Succeeded: [t.noSucceeded, t.noJobsText], Failed: [t.noFailed, t.noFailedText],
  };
  const state = categoryState(category);
  const pending = category === 'Pending';
  const [byType, setByType] = useState(false);
  const summary = usePolled(useCallback(() => pending ? api.fetchPendingSummary() : Promise.resolve(null), [api, pending]));
  const refresh = () => { jobs.refresh(); summary.refresh(); };
  const showTypes = pending && byType && !!summary.data;
  return (
    <Page title={titles[category]} onRefresh={refresh} actions={pending && <LayoutSwitch byType={byType} onChange={setByType} />}>
      <StateTabs current={state} />
      {jobs.failed && <LoadFailed text={t.listFetchError} onRetry={jobs.refresh} />}
      {!jobs.items && !jobs.failed && <LoadingCards />}
      {jobs.items && (jobs.items.length === 0 ? <NoJobs title={empty[category][0]} text={empty[category][1]} /> : (
        <>
          {pending ? summary.data && <NextHour summary={summary.data} /> : <Summary state={state} total={jobs.total} />}
          {showTypes ? <PendingByType summary={summary.data!} /> : <List category={category} jobs={jobs.items} onChange={jobs.refresh} />}
        </>
      ))}
      {!showTypes && <Pager total={jobs.total} page={jobs.page} pageSize={jobs.pageSize} onPage={jobs.setPage} />}
    </Page>
  );
}

function List({ category, jobs, onChange }: { category: JobCategory; jobs: JobListItem[]; onChange: () => void }) {
  switch (category) {
    case 'Pending': return <PendingJobs jobs={jobs} />;
    case 'Running': return <RunningJobs jobs={jobs} />;
    case 'Retrying': return <RetryingJobs jobs={jobs} />;
    case 'Succeeded': return <SucceededJobs jobs={jobs} />;
    default: return <FailedJobs jobs={jobs} onChange={onChange} />;
  }
}

function Summary({ state, total }: { state: JobState; total: number }) {
  const { t, lang } = useI18n();
  const { text } = useStateColors(state);
  return (
    <Box sx={{ ...cardSx, display: 'flex', alignItems: 'center', gap: 1.75, px: 2.5, py: 2 }}>
      <StateIcon state={state} size={44} />
      <Box sx={{ minWidth: 0 }}>
        <Box sx={{ color: text, fontSize: '1.4375rem', fontWeight: 600, lineHeight: 1.15, fontVariantNumeric: 'tabular-nums' }}>{total.toLocaleString(lang)}</Box>
        <Box sx={mutedSx}>{t.summaries[state]}</Box>
      </Box>
    </Box>
  );
}

function StateTabs({ current }: { current: JobState }) {
  const { t, lang } = useI18n();
  const counts = useJobMetrics();
  const mode = useTheme().palette.mode;
  const nav = useRef<HTMLElement>(null);
  useEffect(() => {
    const tab = nav.current?.querySelector<HTMLElement>('[data-current]');
    if (nav.current && tab) nav.current.scrollLeft = tab.offsetLeft - nav.current.offsetLeft - 4;
  }, [current]);
  return (
    <Box component="nav" ref={nav} aria-label={t.jobs} sx={{ display: { xs: 'flex', md: 'none' }, gap: 1, overflowX: 'auto', p: 0.5, m: -0.5 }}>
      {jobCategories(t).map(c => {
        const { soft, text } = stateColors(mode, c.key);
        const on = c.key === current;
        return (
          <Box key={c.key} data-current={on || undefined} sx={{ flexShrink: 0 }}><WayLink
            path={`jobs/category/${c.key}`}
            sx={{
              display: 'inline-flex', alignItems: 'center', flexShrink: 0, gap: 1, minHeight: 44, px: 1.75, borderRadius: '8px', border: 1, whiteSpace: 'nowrap',
              fontSize: '0.875rem', fontWeight: 500, borderColor: on ? soft : 'divider', bgcolor: on ? soft : 'background.paper', color: on ? text : 'text.primary',
            }}
          >
            {c.label} {counts[c.key].toLocaleString(lang)}
          </WayLink></Box>
        );
      })}
    </Box>
  );
}
