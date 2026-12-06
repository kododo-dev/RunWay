import Box from '@mui/material/Box';
import AccessTimeIcon from '@mui/icons-material/AccessTime';
import { EmptyState, Section, codeSx } from '@kododo-dev/way-shell';
import { useApi } from '../api/api';
import Page from '../components/layout/Page';
import { LoadFailed, LoadingCards, Pager, RecurrenceIcon } from '../components/layout/parts';
import { JobName, LinkCard, gridSx, mutedSx } from '../components/layout/states';
import DayPlan, { DayPlanLegend } from '../components/recurrences/DayPlan';
import { cronInWords } from '../utils/cron';
import { shortDate, timeUntil, useNow } from '../utils/time';
import { usePage } from '../utils/usePage';
import { useI18n } from '../i18n/i18n';

export default function RecurrencesPage() {
  const api = useApi();
  const { t, lang } = useI18n();
  const now = useNow();
  const list = usePage(api.fetchRecurrences);
  return (
    <Page title={t.recurrences} onRefresh={list.refresh}>
      {list.failed && <LoadFailed text={t.listFetchError} onRetry={list.refresh} />}
      {!list.items && !list.failed && <LoadingCards />}
      {list.items?.length === 0 && <Section flush><EmptyState title={t.noRecurrences} text={t.noRecurrencesText} /></Section>}
      {list.items && list.items.length > 0 && (
        <>
          <DayPlanLegend />
          <Box sx={gridSx(340)}>
            {list.items.map(r => {
              const words = cronInWords(r.rule, lang);
              return (
                <LinkCard key={r.id} path={`recurrences/${encodeURIComponent(r.id)}`}>
                  <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5 }}>
                    <RecurrenceIcon />
                    <Box sx={{ minWidth: 0 }}>
                      <JobName size="1rem">{r.id}</JobName>
                      <Box component="span" title={r.type.fullName} sx={{ ...mutedSx, overflowWrap: 'anywhere' }}>{r.type.name}</Box>
                    </Box>
                  </Box>
                  <Box>
                    {words && <Box sx={{ fontSize: '0.875rem', fontWeight: 500 }}>{words}</Box>}
                    <Box sx={{ ...codeSx, color: words ? 'text.secondary' : 'text.primary' }}>{r.rule}</Box>
                  </Box>
                  <DayPlan runs={r.dayRuns} />
                  {r.nextRuns.length > 0 && (
                    <Box sx={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 1, fontSize: '0.875rem', mt: 'auto' }}>
                      <AccessTimeIcon aria-hidden sx={{ fontSize: 18, color: 'text.secondary' }} />
                      <Box component="span" sx={mutedSx}>{t.nextRun}</Box>
                      <Box component="span" sx={{ fontWeight: 600, fontVariantNumeric: 'tabular-nums' }}>{shortDate(r.nextRuns[0], now, lang)}, {timeUntil(r.nextRuns[0], now, t)}</Box>
                    </Box>
                  )}
                </LinkCard>
              );
            })}
          </Box>
        </>
      )}
      <Pager total={list.total} page={list.page} pageSize={list.pageSize} onPage={list.setPage} />
    </Page>
  );
}
