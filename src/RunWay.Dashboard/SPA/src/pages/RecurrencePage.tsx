import { useCallback, useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTheme } from '@mui/material/styles';
import EventIcon from '@mui/icons-material/EventOutlined';
import { Fact, LoadingRows, Section, codeSx } from '@kododo-dev/way-shell';
import { useApi } from '../api/api';
import type { JobListItem, Recurrence } from '../api/api.model';
import Page from '../components/layout/Page';
import { LoadFailed, LoadingCards, Nothing, Pager, Payload, RecurrenceIcon, twoColumnsSx } from '../components/layout/parts';
import { StateTag, WayLink, cardSx, mutedSx, useStateColors } from '../components/layout/states';
import DayPlan from '../components/recurrences/DayPlan';
import { cronInWords } from '../utils/cron';
import { jobState, stateColors, stateIcons } from '../utils/jobStates';
import { localDate, stateName } from '../utils/jobUtils';
import { shortDate, timeUntil, useNow } from '../utils/time';
import { usePage } from '../utils/usePage';
import { useI18n } from '../i18n/i18n';

const REFRESH_INTERVAL = 30000;

export default function RecurrencePage() {
  const { id = '' } = useParams<{ id: string }>();
  return <RecurrenceView key={id} id={id} />;
}

function RecurrenceView({ id }: { id: string }) {
  const api = useApi();
  const { t, lang } = useI18n();
  const now = useNow();
  const { mark } = useStateColors('pending');
  const [recurrence, setRecurrence] = useState<Recurrence | null>(null);
  const [failed, setFailed] = useState(false);
  const jobs = usePage(useCallback((page: number) => api.fetchRecurrenceJobs(id, page), [api, id]));

  const load = useCallback(() =>
    api.fetchRecurrence(id).then(data => { setRecurrence(data); setFailed(false); }, () => setFailed(true)), [api, id]);
  useEffect(() => {
    load();
    const interval = setInterval(load, REFRESH_INTERVAL);
    return () => clearInterval(interval);
  }, [load]);

  const words = recurrence && cronInWords(recurrence.rule, lang);
  const next = recurrence?.nextRuns[0];
  return (
    <Page title={id} subtitle={t.recurrences} onRefresh={() => { load(); jobs.refresh(); }}>
      {failed && <LoadFailed text={t.recurrenceFetchError} onRetry={load} />}
      {!recurrence && !failed && <LoadingCards />}
      {recurrence && (
        <>
          <Box sx={{ ...cardSx, p: 2.5, display: 'flex', flexDirection: 'column', gap: 2 }}>
            <Box sx={{ display: 'flex', alignItems: 'center', gap: 2 }}>
              <RecurrenceIcon size={44} />
              <Box sx={{ minWidth: 0 }}>
                <Typography sx={{ fontSize: '1.125rem', fontWeight: 600 }}>{words ?? recurrence.rule}</Typography>
                {next && <Box sx={{ ...mutedSx, fontSize: '0.875rem' }}>{t.nextRun} {shortDate(next, now, lang)}, {timeUntil(next, now, t)}</Box>}
              </Box>
            </Box>
            <DayPlan runs={recurrence.dayRuns} />
          </Box>
          <Box sx={twoColumnsSx}>
            <Section title={t.recentRuns} flush>
              {jobs.failed && <Box sx={{ p: 2 }}><LoadFailed text={t.listFetchError} onRetry={jobs.refresh} /></Box>}
              {!jobs.items ? !jobs.failed && <LoadingRows rows={3} /> : jobs.items.length === 0 ? <Nothing>{t.noJobs}</Nothing> : (
                <>
                  <RunCells jobs={[...jobs.items].reverse()} />
                  {jobs.items.map(j => (
                    <WayLink key={j.id} path={`jobs/${j.id}`} sx={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 1.5, px: 2.5, py: 1.25, borderTop: 1, borderColor: 'divider', fontSize: '0.875rem', '&:hover': { bgcolor: 'action.hover' } }}>
                      <Box sx={{ minWidth: 130 }}><StateTag state={jobState(j)} /></Box>
                      <Box component="span" sx={{ flex: 1, fontVariantNumeric: 'tabular-nums' }}>{localDate(j.scheduledAt, lang)}</Box>
                      <Box component="span" sx={mutedSx}>#{j.id}</Box>
                    </WayLink>
                  ))}
                </>
              )}
              <Pager total={jobs.total} page={jobs.page} pageSize={jobs.pageSize} onPage={jobs.setPage} />
            </Section>
            <Stack spacing={2} sx={{ minWidth: 0 }}>
              {recurrence.nextRuns.length > 0 && (
                <Section title={t.nextRuns}>
                  {recurrence.nextRuns.map(r => (
                    <Box key={r} sx={{ display: 'flex', alignItems: 'center', gap: 1.5, py: 0.75, fontSize: '0.875rem', fontVariantNumeric: 'tabular-nums' }}>
                      <EventIcon aria-hidden sx={{ fontSize: 18, color: mark }} />
                      <Box component="span" sx={{ flex: 1, fontWeight: 600 }}>{shortDate(r, now, lang)}</Box>
                      <Box component="span" sx={mutedSx}>{timeUntil(r, now, t)}</Box>
                    </Box>
                  ))}
                </Section>
              )}
              <Section title={t.details}>
                <Box component="dl" sx={{ m: 0, display: 'grid', gap: 2 }}>
                  <Fact name={t.schedule}><Box component="span" sx={codeSx}>{recurrence.rule}</Box></Fact>
                  <Fact name={t.columnType}><Box component="span" sx={codeSx}>{recurrence.type.fullName}</Box></Fact>
                </Box>
              </Section>
              <Payload data={recurrence.data} />
            </Stack>
          </Box>
        </>
      )}
    </Page>
  );
}

function RunCells({ jobs }: { jobs: JobListItem[] }) {
  const { t, lang } = useI18n();
  const mode = useTheme().palette.mode;
  return (
    <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75, p: 2.5 }}>
      {jobs.map(j => {
        const state = jobState(j);
        const { soft, text } = stateColors(mode, state);
        const Icon = stateIcons[state];
        return (
          <WayLink
            key={j.id}
            path={`jobs/${j.id}`}
            label={`${localDate(j.scheduledAt, lang)}, ${stateName(state, t)}`}
            sx={{ width: 44, height: 44, borderRadius: '8px', bgcolor: soft, color: text, display: 'flex', alignItems: 'center', justifyContent: 'center', '&:hover': { outline: '1px solid', outlineColor: text } }}
          >
            <Icon aria-hidden sx={{ fontSize: 20 }} />
          </WayLink>
        );
      })}
    </Box>
  );
}
