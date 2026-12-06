import { useEffect } from 'react';
import { Routes, Route } from 'react-router-dom';
import { JobMetricsProvider } from './context/JobMetricsContext';
import { RunnersProvider } from './context/RunnersContext';
import { RecurrencesProvider } from './context/RecurrencesContext';
import SideMenu from './components/layout/SideMenu';
import DashboardPage from './pages/DashboardPage';
import JobsPage from './pages/JobsPage';
import JobPage from './pages/JobPage';
import RecurrencesPage from './pages/RecurrencesPage';
import RecurrencePage from './pages/RecurrencePage';
import RunnersPage from './pages/RunnersPage';
import RunnerPage from './pages/RunnerPage';
import { useWayNavigate } from './utils/useWayNavigate';

function ToDashboard() {
  const navigate = useWayNavigate();
  useEffect(() => navigate('/', { replace: true }), [navigate]);
  return null;
}

function App() {
  return (
    <JobMetricsProvider>
      <RunnersProvider>
        <RecurrencesProvider>
          <SideMenu />
                      <Routes>
            <Route index element={<DashboardPage />} />
            <Route path="jobs/category/:category" element={<JobsPage />} />
            <Route path="jobs/:id" element={<JobPage />} />
            <Route path="recurrences" element={<RecurrencesPage />} />
            <Route path="recurrences/:id" element={<RecurrencePage />} />
            <Route path="runners" element={<RunnersPage />} />
            <Route path="runners/:id" element={<RunnerPage />} />
            <Route path="*" element={<ToDashboard />} />
          </Routes>
        </RecurrencesProvider>
      </RunnersProvider>
    </JobMetricsProvider>
  );
}

export default App;
