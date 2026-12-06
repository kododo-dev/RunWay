import { useCallback, useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import { ApiError, Fact, Section, codeSx } from '@kododo-dev/way-shell';
import { useApi } from '../api/api';
import type { RunnerDetails } from '../api/api.model';
import { RunningRow } from '../components/jobs/JobLists';
import Page from '../components/layout/Page';
import { LoadFailed, LoadingCards, Nothing, twoColumnsSx } from '../components/layout/parts';
import { StateBanner } from '../components/layout/states';
import { formatRelativeTime, localDate } from '../utils/jobUtils';
import { useI18n } from '../i18n/i18n';

export default function RunnerPage() {
  const { id = '' } = useParams<{ id: string }>();
  return <RunnerView key={id} id={id} />;
}

function RunnerView({ id }: { id: string }) {
  const api = useApi();
  const { t, lang } = useI18n();
  const [runner, setRunner] = useState<RunnerDetails | null>(null);
  const [failed, setFailed] = useState<'missing' | 'error' | null>(null);

  const load = useCallback(() => api.fetchRunner(id).then(
    data => { setRunner(data); setFailed(data ? null : 'missing'); },
    e => setFailed(e instanceof ApiError && e.status === 404 ? 'missing' : 'error')), [api, id]);

  useEffect(() => {
    load();
    const interval = setInterval(load, 5000);
    return () => clearInterval(interval);
  }, [load]);

  const online = runner?.status === 'Online';
  return (
    <Page title={runner?.name ?? t.runner} subtitle={runner && t.runners} onRefresh={load}>
      {failed === 'missing' && <Alert severity="warning">{t.runnerNoLongerRegistered}</Alert>}
      {failed === 'error' && <LoadFailed text={t.runnerFetchError} onRetry={load} />}
      {!runner && !failed && <LoadingCards />}
      {runner && (
        <>
          <StateBanner
            state={online ? 'succeeded' : 'failed'}
            title={online ? t.online : t.offline}
            text={`${t.lastSeen}: ${formatRelativeTime(runner.lastSeenAt, t)}.${online ? '' : ` ${t.checkServer}`}`}
          />
          <Box sx={twoColumnsSx}>
            <Stack spacing={2} sx={{ minWidth: 0 }}>
              <Section title={t.activeJobs} flush>
                {runner.jobs.length === 0 ? <Nothing>{t.noActiveJobs}</Nothing> : runner.jobs.map(j => <RunningRow key={j.id} job={j} />)}
              </Section>
              <Section title={t.jobTypes}>
                {runner.jobTypes.length === 0 ? t.none : (
                  <Box component="ul" sx={{ m: 0, p: 0, listStyle: 'none', display: 'flex', flexWrap: 'wrap', gap: 1 }}>
                    {runner.jobTypes.map(type => (
                      <Box key={type.fullName} component="li" title={type.fullName} sx={{ ...codeSx, border: 1, borderColor: 'divider', bgcolor: 'action.hover', borderRadius: '6px', px: 1.25, py: 0.5, overflowWrap: 'anywhere' }}>{type.name}</Box>
                    ))}
                  </Box>
                )}
              </Section>
            </Stack>
            <Section title={t.details}>
              <Box component="dl" sx={{ m: 0, display: 'grid', gap: 2 }}>
                <Fact name={t.registered}>{localDate(runner.createdAt, lang)}</Fact>
                <Fact name={t.lastSeen}>{localDate(runner.lastSeenAt, lang)}</Fact>
                <Fact name={t.columnId}><Box component="span" sx={codeSx}>{runner.id}</Box></Fact>
              </Box>
            </Section>
          </Box>
        </>
      )}
    </Page>
  );
}
