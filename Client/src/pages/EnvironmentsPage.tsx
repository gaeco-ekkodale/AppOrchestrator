// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {useNavigate} from "react-router-dom";
import {createRoute} from "@/utils/routing";
import {useState} from "react";
import {
  Alert,
  Box,
  Button,
  Card,
  Chip,
  CircularProgress,
  Container,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Divider,
  IconButton,
  Paper,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import AddIcon from "@mui/icons-material/Add";
import DeleteIcon from "@mui/icons-material/Delete";
import PublicIcon from "@mui/icons-material/Public";
import LayersIcon from "@mui/icons-material/Layers";
import {useNetworks} from "@/features/networks/hooks/useNetworks";
import {
  useCreateNetworkMutation,
  useDeleteNetworkMutation,
} from "@/features/networks/hooks/useNetworkMutations";
import {getSharedVariablesForNetwork} from "@/features/networks/sharedVariables";
import {getVersionMode} from "@/features/networks/components/VersionFilterEditor";
import {LoadingSpinner} from "@/features/shared/components";
import {getApiErrorMessage} from "@/utils/errorMessages";

// ---------------------------------------------------------------------------
// EnvironmentsPage
// ---------------------------------------------------------------------------
function EnvironmentsPage() {
  const {networks, isLoading, error} = useNetworks();
  const navigate = useNavigate();

  const [createOpen, setCreateOpen] = useState(false);
  const [newName, setNewName] = useState("");
  const [deleteTarget, setDeleteTarget] = useState<string | null>(null);

  // Versions and shared variables are set on the environment's own page, which opens next.
  const createMutation = useCreateNetworkMutation((created) => {
    setCreateOpen(false);
    setNewName("");
    if (created.name) navigate(createRoute(`/environments/${created.name}`));
  });

  const deleteMutation = useDeleteNetworkMutation(() => {
    setDeleteTarget(null);
  });

  const handleCreateClose = () => {
    setCreateOpen(false);
    setNewName("");
  };

  const handleCreate = () => createMutation.mutate({name: newName.trim()});

  const formatDate = (iso?: string) => {
    if (!iso) return "–";
    return new Date(iso).toLocaleDateString("de-DE", {
      year: "numeric",
      month: "short",
      day: "numeric",
    });
  };

  if (isLoading) return <LoadingSpinner />;

  return (
    <Container maxWidth="xl" sx={{py: 4}}>
      <Paper sx={{px: 3, py: 2, mb: 3, borderRadius: 2}}>
        <Box sx={{display: "flex", alignItems: "center", gap: 1.5}}>
          <PublicIcon color="primary" />
          <Typography
            variant="h5"
            sx={{
              fontWeight: "bold",
              flexGrow: 1
            }}>
            Environments
          </Typography>
          <Chip label={networks.length} size="small" color="primary" sx={{mr: 1}} />
          <Button
            variant="contained"
            startIcon={<AddIcon />}
            size="small"
            onClick={() => setCreateOpen(true)}
          >
            New environment
          </Button>
        </Box>
      </Paper>

      {error && (
        <Alert severity="error" sx={{mb: 3}}>
          {getApiErrorMessage(error, "The environments could not be loaded")}
        </Alert>
      )}

      {networks.length === 0 ? (
        <Paper sx={{p: 6, textAlign: "center"}}>
          <PublicIcon sx={{fontSize: 64, color: "text.secondary", mb: 2}} />
          <Typography variant="h6" gutterBottom sx={{
            color: "text.secondary"
          }}>
            No environments yet
          </Typography>
          <Typography
            variant="body2"
            sx={{
              color: "text.secondary",
              mb: 3
            }}>
            Stacks in the same environment can talk to each other and share variables.
          </Typography>
          <Button variant="contained" startIcon={<AddIcon />} onClick={() => setCreateOpen(true)}>
            Create your first environment
          </Button>
        </Paper>
      ) : (
        <Card sx={{borderRadius: 2}}>
          <TableContainer>
            <Table>
              <TableHead>
                <TableRow>
                  <TableCell sx={{fontWeight: "bold"}}>Name</TableCell>
                  <TableCell sx={{fontWeight: "bold"}}>Stacks</TableCell>
                  <TableCell sx={{fontWeight: "bold", whiteSpace: "nowrap"}}>
                    Shared vars
                  </TableCell>
                  <TableCell sx={{fontWeight: "bold", whiteSpace: "nowrap"}}>
                    Versions
                  </TableCell>
                  <TableCell sx={{fontWeight: "bold", whiteSpace: "nowrap"}}>Created</TableCell>
                  <TableCell align="right" sx={{width: 56}} />
                </TableRow>
              </TableHead>
              <TableBody>
                {networks.map((env) => (
                  <TableRow
                    key={env.name}
                    hover
                    onClick={() => navigate(createRoute(`/environments/${env.name}`))}
                    sx={{cursor: "pointer"}}
                  >
                    <TableCell>
                      <Box sx={{display: "flex", alignItems: "center", gap: 1}}>
                        <PublicIcon fontSize="small" color="primary" />
                        <Typography noWrap sx={{
                          fontWeight: "medium"
                        }}>
                          {env.name}
                        </Typography>
                      </Box>
                    </TableCell>

                    <TableCell>
                      {env.stacks && env.stacks.length > 0 ? (
                        <Box sx={{display: "flex", flexWrap: "wrap", gap: 0.5}}>
                          {env.stacks.map((s) => (
                            <Chip
                              key={s.dockerProjectName}
                              label={s.stackName ?? s.dockerProjectName}
                              size="small"
                              icon={<LayersIcon />}
                              variant="outlined"
                              sx={{maxWidth: "100%"}}
                            />
                          ))}
                        </Box>
                      ) : (
                        <Typography variant="body2" sx={{
                          color: "text.secondary"
                        }}>
                          No stacks
                        </Typography>
                      )}
                    </TableCell>

                    <TableCell>
                      <Chip
                        label={getSharedVariablesForNetwork(env).length}
                        size="small"
                        variant="outlined"
                      />
                    </TableCell>

                    <TableCell>
                      {(() => {
                        const suffixList = env.allowedVersionSuffixes ?? [];
                        const vMode = getVersionMode(suffixList);
                        if (vMode === "all") {
                          return (
                            <Typography variant="body2" sx={{
                              color: "text.secondary"
                            }}>All
                                                          </Typography>
                          );
                        }
                        if (vMode === "stable") {
                          return (
                            <Chip
                              label="Stable only"
                              size="small"
                              color="success"
                              variant="outlined"
                            />
                          );
                        }
                        return (
                          <Box sx={{display: "flex", flexWrap: "wrap", gap: 0.5}}>
                            {suffixList.map((s) => (
                              <Chip
                                key={s === "" ? "__stable" : s}
                                label={s === "" ? "Stable" : `-${s}`}
                                size="small"
                                color={s === "" ? "success" : "info"}
                                variant="outlined"
                              />
                            ))}
                          </Box>
                        );
                      })()}
                    </TableCell>

                    <TableCell>
                      <Typography variant="body2" sx={{
                        color: "text.secondary"
                      }}>
                        {formatDate(env.createdAt)}
                      </Typography>
                    </TableCell>

                    <TableCell align="right" sx={{whiteSpace: "nowrap"}}>
                      <Tooltip
                        title={
                          env.stacks && env.stacks.length > 0
                            ? "This environment cannot be deleted while stacks are assigned to it"
                            : "Delete"
                        }
                      >
                        <span>
                          <IconButton
                            size="small"
                            color="error"
                            onClick={(e) => {
                              e.stopPropagation();
                              setDeleteTarget(env.name ?? "");
                            }}
                            disabled={
                              deleteMutation.isPending ||
                              (env.stacks != null && env.stacks.length > 0)
                            }
                          >
                            <DeleteIcon fontSize="small" />
                          </IconButton>
                        </span>
                      </Tooltip>
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        </Card>
      )}

      {/* Create Dialog */}
      <Dialog open={createOpen} onClose={handleCreateClose} maxWidth="sm" fullWidth>
        <DialogTitle>Create a new environment</DialogTitle>
        <Divider />
        <DialogContent sx={{pt: 2}}>
          <Typography
            variant="body2"
            sx={{
              color: "text.secondary",
              mb: 2
            }}>
            Stacks in the same environment can talk to each other and share variables. Versions and
            shared variables are set on the environment's page, which opens after creating it.
          </Typography>
          <TextField
            label="Name"
            value={newName}
            onChange={(e) => setNewName(e.target.value)}
            fullWidth
            autoFocus
            required
            helperText="A unique name, e.g. production or staging"
            onKeyDown={(e) => {
              if (e.key === "Enter" && newName.trim()) handleCreate();
            }}
          />
        </DialogContent>
        <DialogActions sx={{px: 3, pb: 2}}>
          <Button onClick={handleCreateClose} disabled={createMutation.isPending}>
            Cancel
          </Button>
          <Button
            variant="contained"
            onClick={handleCreate}
            disabled={!newName.trim() || createMutation.isPending}
            startIcon={
              createMutation.isPending ? (
                <CircularProgress size={16} color="inherit" />
              ) : (
                <AddIcon />
              )
            }
          >
            Create
          </Button>
        </DialogActions>
      </Dialog>

      {/* Environment Settings Dialog */}
      {/* Delete Confirmation */}
      <Dialog
        open={deleteTarget !== null}
        onClose={() => setDeleteTarget(null)}
        maxWidth="xs"
        fullWidth
      >
        <DialogTitle>Delete environment?</DialogTitle>
        <DialogContent>
          <DialogContentText>
            The environment <strong>{deleteTarget}</strong> is deleted for good, and its Docker
            network with it.
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteTarget(null)} disabled={deleteMutation.isPending}>
            Cancel
          </Button>
          <Button
            variant="contained"
            color="error"
            onClick={() => deleteTarget && deleteMutation.mutate(deleteTarget)}
            disabled={deleteMutation.isPending}
            startIcon={
              deleteMutation.isPending ? (
                <CircularProgress size={16} color="inherit" />
              ) : (
                <DeleteIcon />
              )
            }
          >
            Delete
          </Button>
        </DialogActions>
      </Dialog>
    </Container>
  );
}

export default EnvironmentsPage;
