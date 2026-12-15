// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {useAuth} from "react-oidc-context";
import {Navigate, Route, Routes, useLocation} from "react-router-dom";
import {useEffect, useLayoutEffect, useRef, type RefObject} from "react";
import {OpenAPI as OrchestratorOpenAPI} from "./api/orchestrator";
import {ToastProvider} from "./features/shared/contexts/ToastContext";
import {ProjectBasketProvider} from "./features/projectDeploy/context/ProjectBasketContext";
import {OperationStreamProvider} from "./features/operations/OperationStreamContext";
import {AppNavigation} from "./layout/AppNavigation";
import {SystemWarningsBanner} from "./features/system/SystemWarningsBanner";
import StacksPage from "./pages/StacksPage";
import StackDetailPage from "./pages/StackDetailPage";
import DeployStackPage from "./pages/DeployStackPage";
import RegistriesPage from "./pages/RegistriesPage";
import RegistryFormPage from "./pages/RegistryFormPage";
import ContainerRegistriesPage from "./pages/ContainerRegistriesPage";
import ContainerRegistryFormPage from "./pages/ContainerRegistryFormPage";
import AppStorePage from "./pages/AppStorePage";
import DeployFromStorePage from "./pages/DeployFromStorePage";
import ProjectDeployPage from "./pages/ProjectDeployPage";
import EnvironmentsPage from "./pages/EnvironmentsPage";
import EnvironmentDetailPage from "./pages/EnvironmentDetailPage";
import {QueryClient, QueryClientProvider} from "@tanstack/react-query";
import {Box, CssBaseline, ThemeProvider} from "@mui/material";
import {appTheme} from "./theme/appTheme";
import Tour from "./features/tour/Tour";
import {TOUR_KEY, TOUR_MODULE_NAME, TOUR_PANELS} from "./features/tour/tourContent";
import "./index.css";

OrchestratorOpenAPI.BASE = import.meta.env.VITE_API_URL;
const queryClient = new QueryClient();

/**
 * Puts every route change back at the top.
 *
 * A single-page app keeps the scroll offset of the page you came from, which is most
 * noticeable right after a deploy: you scroll down to reach the button, and the stack's
 * detail page then opens at that same offset instead of at the header that says what is
 * happening.
 *
 * Every scrollable ancestor is reset, not just one. Standalone it is the document that
 * scrolls; mounted as a module inside the platform shell it is one of the host's containers,
 * which this app does not know the shape of. Walking up from our own root covers both without
 * having to guess. Layout effect, so it happens before the new page is painted.
 */
function ScrollToTop({containerRef}: {containerRef: RefObject<HTMLElement | null>}) {
  const {pathname} = useLocation();

  useLayoutEffect(() => {
    // scrollTo rather than assigning scrollTop: the walk starts at our own node, and
    // assigning through it counts as modifying a prop.
    for (let el = containerRef.current; el; el = el.parentElement) {
      if (el.scrollTop !== 0) el.scrollTo(0, 0);
    }

    window.scrollTo(0, 0);
  }, [pathname, containerRef]);

  return null;
}

function App() {
  const auth = useAuth();
  const scrollContainer = useRef<HTMLDivElement>(null);

  // Set tokens synchronously during render so queries in child components
  // never fire a request without a token (avoids a 401 on first render).
  const token = auth.user?.access_token;
  OrchestratorOpenAPI.TOKEN = token;

  useEffect(() => {
    OrchestratorOpenAPI.TOKEN = token;
  }, [token]);

  return (
    <QueryClientProvider client={queryClient}>
      <ThemeProvider theme={appTheme}>
        <CssBaseline />
        <ToastProvider>
          <OperationStreamProvider>
          <ProjectBasketProvider>
          <Box
            sx={{
              display: "flex",
              flexDirection: "column",
              minHeight: "100vh",
            }}
          >
            <AppNavigation />
            <SystemWarningsBanner />
            {/* Fixed to the bottom right of the viewport, same as in every other module. */}
            <Tour tourKey={TOUR_KEY} moduleName={TOUR_MODULE_NAME} panels={TOUR_PANELS} />
            <Box ref={scrollContainer} sx={{flex: 1, overflow: "auto"}}>
              <ScrollToTop containerRef={scrollContainer} />
              <Routes>
                {/* Redirect root to stacks */}
                <Route path="/" element={<Navigate to="stacks" replace />} />

                {/* Stacks */}
                <Route path="/stacks" element={<StacksPage />} />
                <Route path="/stacks/deploy" element={<DeployStackPage />} />
                <Route path="/stacks/:id" element={<StackDetailPage />} />

                {/* Registries */}
                <Route path="/registries" element={<RegistriesPage />} />
                <Route path="/registries/new" element={<RegistryFormPage />} />
                <Route path="/registries/:id/edit" element={<RegistryFormPage />} />

                {/* Container Registries */}
                <Route path="/container-registries" element={<ContainerRegistriesPage />} />
                <Route path="/container-registries/new" element={<ContainerRegistryFormPage />} />
                <Route
                  path="/container-registries/:id/edit"
                  element={<ContainerRegistryFormPage />}
                />

                {/* App Store */}
                <Route path="/store" element={<AppStorePage />} />
                <Route
                  path="/store/configure/:registryId/:packageId/:version"
                  element={<DeployFromStorePage />}
                />
                <Route path="/store/project-deploy" element={<ProjectDeployPage />} />

                {/* Environments */}
                <Route path="/environments" element={<EnvironmentsPage />} />
                <Route path="/environments/:name" element={<EnvironmentDetailPage />} />
              </Routes>
            </Box>
          </Box>
          </ProjectBasketProvider>
          </OperationStreamProvider>
        </ToastProvider>
      </ThemeProvider>
    </QueryClientProvider>
  );
}

export default App;
