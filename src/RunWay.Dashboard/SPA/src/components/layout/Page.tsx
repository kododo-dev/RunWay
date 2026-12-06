import type { ReactNode } from 'react';
import Box from '@mui/material/Box';
import IconButton from '@mui/material/IconButton';
import Stack from '@mui/material/Stack';
import Tooltip from '@mui/material/Tooltip';
import RefreshIcon from '@mui/icons-material/Refresh';
import { PageHeader, pageSx } from '@kododo-dev/way-shell';
import { useI18n } from '../../i18n/i18n';

interface PageProps {
  title: ReactNode;
  subtitle?: ReactNode;
  actions?: ReactNode;
  onRefresh?: () => void;
  children: ReactNode;
}

export default function Page({ title, subtitle, actions, onRefresh, children }: PageProps) {
  const { t } = useI18n();
  return (
    <Box sx={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
      <PageHeader title={title} subtitle={subtitle}>
        {actions}
        {onRefresh && (
          <Tooltip title={t.refresh}>
            <IconButton onClick={onRefresh} aria-label={t.refresh}><RefreshIcon fontSize="small" /></IconButton>
          </Tooltip>
        )}
      </PageHeader>
      <Box sx={pageSx}><Stack spacing={2.5} useFlexGap>{children}</Stack></Box>
    </Box>
  );
}
