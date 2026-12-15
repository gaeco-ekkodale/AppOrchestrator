// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { createContext, ReactNode, useCallback, useContext, useEffect, useRef, useState } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { OpenAPI, OperationDTO, OperationLogLine, OperationState, OperationsService } from "@/api/orchestrator";
import { stacksQueryKeys } from "@/features/stacks/queries";
import {
  awaitOperation,
  BACKSTOP_POLL_INTERVAL_MS,
  isTerminal,
  OperationFailedError,
} from "./awaitOperation";
import { operationQueryKeys } from "./queries";

/**
 * How often an operation is polled while the stream is also watching. The stream normally
 * wins; this only catches a dropped event or a proxy that swallows the stream entirely.
 */
/**
 * How long state changes are collected before the stack list is refetched.
 *
 * One bulk action emits three events per stack, and the stack list is an expensive read - a
 * full Docker snapshot. Long enough to turn a burst into one refetch, short enough that no
 * one sees the delay.
 */
const STACK_REFRESH_DEBOUNCE_MS = 300;

/** Backoff between reconnect attempts. Each attempt needs a fresh single-use ticket. */
const RECONNECT_DELAY_MS = 3000;

interface HelloEvent {
  serverInstanceId: string;
  resync: boolean;
  activeOperations: OperationDTO[];
}

interface OperationStreamValue {
  /** Whether the event stream is currently connected. */
  connected: boolean;

  /**
   * Calls back with every line an operation produces from now on. Returns an unsubscribe
   * function. The lines already written before subscribing come from the log endpoint.
   */
  subscribeToLog: (operationId: string, onLine: (line: OperationLogLine) => void) => () => void;

  /**
   * Waits for an operation to finish, using the stream when it is up and polling as a
   * safety net. Rejects with the server's own error message when the operation failed.
   */
  waitForOperation: (operationId: string) => Promise<OperationDTO>;
}

const OperationStreamContext = createContext<OperationStreamValue | undefined>(undefined);

type Waiter = {
  resolve: (operation: OperationDTO) => void;
  reject: (error: unknown) => void;
};

/**
 * Keeps one connection to the operation event stream for the whole app.
 *
 * One connection, not one per stack card: HTTP/1.1 allows six per host, so a list of stacks
 * would exhaust the browser's connection pool and stall ordinary requests.
 */
export function OperationStreamProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [connected, setConnected] = useState(false);

  const waiters = useRef(new Map<string, Waiter[]>());
  const logListeners = useRef(new Map<string, Set<(line: OperationLogLine) => void>>());
  const lastEventId = useRef<number | undefined>(undefined);
  const serverInstanceId = useRef<string | undefined>(undefined);

  const refreshTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

  const invalidateStacks = useCallback(() => {
    if (refreshTimer.current) return;

    refreshTimer.current = setTimeout(() => {
      refreshTimer.current = undefined;
      queryClient.invalidateQueries({ queryKey: stacksQueryKeys.all });
    }, STACK_REFRESH_DEBOUNCE_MS);
  }, [queryClient]);

  const settle = useCallback((operation: OperationDTO) => {
    if (!operation.id || !isTerminal(operation.state)) return;

    const pending = waiters.current.get(operation.id);
    if (!pending) return;

    waiters.current.delete(operation.id);

    for (const waiter of pending) {
      if (operation.state === OperationState.SUCCEEDED) waiter.resolve(operation);
      else waiter.reject(new OperationFailedError(operation));
    }
  }, []);

  useEffect(() => {
    let source: EventSource | undefined;
    let reconnectTimer: ReturnType<typeof setTimeout> | undefined;
    let closed = false;

    const scheduleReconnect = () => {
      if (closed || reconnectTimer) return;
      reconnectTimer = setTimeout(() => {
        reconnectTimer = undefined;
        void connect();
      }, RECONNECT_DELAY_MS);
    };

    const connect = async () => {
      if (closed) return;

      let ticket: string;
      try {
        ticket = (await OperationsService.createStreamTicket()).ticket ?? "";
      } catch {
        // Not signed in yet, or the API is down. Either way, try again shortly.
        scheduleReconnect();
        return;
      }

      if (closed || !ticket) return;

      const params = new URLSearchParams({ ticket });

      // The browser only resends Last-Event-ID on its own reconnects. We reconnect by hand,
      // because every attempt needs a new single-use ticket, so the position travels in the
      // query string instead.
      if (lastEventId.current !== undefined) params.set("lastEventId", String(lastEventId.current));

      source = new EventSource(`${OpenAPI.BASE}/api/operations/stream?${params}`);

      source.addEventListener("hello", (event) => {
        const hello = JSON.parse((event as MessageEvent<string>).data) as HelloEvent;
        setConnected(true);

        const restarted =
          serverInstanceId.current !== undefined && serverInstanceId.current !== hello.serverInstanceId;

        serverInstanceId.current = hello.serverInstanceId;

        // A restarted server lost every operation it was tracking, and a gap in the replay
        // means we cannot know what changed. Either way the live stack state is the truth.
        if (restarted || hello.resync) lastEventId.current = undefined;

        // Unconditionally, not only on a resync: stack events are not replayed, so anything
        // Docker did while this client was away is only recoverable by reading again.
        invalidateStacks();

        for (const operation of hello.activeOperations) settle(operation);
      });

      source.addEventListener("log", (event) => {
        const message = event as MessageEvent<string>;
        if (message.lastEventId) lastEventId.current = Number(message.lastEventId);

        const line = JSON.parse(message.data) as OperationLogLine;
        if (!line.operationId) return;

        for (const listener of logListeners.current.get(line.operationId) ?? []) listener(line);
      });

      source.addEventListener("stack", (event) => {
        // Docker changed the stack on its own - a healthcheck going green, a container
        // exiting, someone on the CLI. The event says which stack, not what happened, so the
        // only sensible reaction is to read it again.
        const { projectName } = JSON.parse((event as MessageEvent<string>).data) as {
          projectName: string;
        };

        invalidateStacks();
        if (projectName)
          queryClient.invalidateQueries({ queryKey: stacksQueryKeys.detail(projectName) });
      });

      source.addEventListener("operation", (event) => {
        const message = event as MessageEvent<string>;
        if (message.lastEventId) lastEventId.current = Number(message.lastEventId);

        const operation = JSON.parse(message.data) as OperationDTO;

        // Keep the operation's own cache entry current, so anything showing it - the log
        // dialog above all - reads the pushed value instead of polling for it.
        if (operation.id)
          queryClient.setQueryData(operationQueryKeys.detail(operation.id), operation);

        // Refresh on every change: the stack status shows the operation while it runs, and
        // the real Docker state once it is over.
        invalidateStacks();
        settle(operation);
      });

      source.onerror = () => {
        setConnected(false);
        source?.close();
        source = undefined;
        scheduleReconnect();
      };
    };

    void connect();

    return () => {
      closed = true;
      if (reconnectTimer) clearTimeout(reconnectTimer);
      if (refreshTimer.current) clearTimeout(refreshTimer.current);
      source?.close();
      setConnected(false);
    };
  }, [invalidateStacks, queryClient, settle]);

  const waitForOperation = useCallback(
    (operationId: string) => {
      const streamed = new Promise<OperationDTO>((resolve, reject) => {
        const pending = waiters.current.get(operationId) ?? [];
        pending.push({ resolve, reject });
        waiters.current.set(operationId, pending);
      });

      // Race rather than choose: both watch the same server, so whichever notices first is
      // right, and neither being available alone can leave the caller hanging.
      return Promise.race([streamed, awaitOperation(operationId, BACKSTOP_POLL_INTERVAL_MS)]);

    },
    [],
  );

  const subscribeToLog = useCallback(
    (operationId: string, onLine: (line: OperationLogLine) => void) => {
      const listeners = logListeners.current.get(operationId) ?? new Set();
      listeners.add(onLine);
      logListeners.current.set(operationId, listeners);

      return () => {
        listeners.delete(onLine);
        if (listeners.size === 0) logListeners.current.delete(operationId);
      };
    },
    [],
  );

  return (
    <OperationStreamContext.Provider value={{ connected, subscribeToLog, waitForOperation }}>
      {children}
    </OperationStreamContext.Provider>
  );
}

/**
 * Access to the operation event stream.
 *
 * Falls back to plain polling when used outside the provider, so a component is never left
 * without a way to follow an operation.
 */
export function useOperationStream(): OperationStreamValue {
  const context = useContext(OperationStreamContext);

  if (!context) {
    return {
      connected: false,
      subscribeToLog: () => () => {},
      waitForOperation: (operationId: string) => awaitOperation(operationId),
    };
  }

  return context;
}
