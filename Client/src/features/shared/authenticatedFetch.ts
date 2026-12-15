// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { OpenAPI } from "@/api/orchestrator/core/OpenAPI";

/**
 * A fetch that carries the bearer token, for the endpoints the generated client cannot serve.
 *
 * Everything that speaks JSON goes through the generated client. What is left is the handful
 * of endpoints that move bytes — a file downloaded, an archive uploaded — where the generated
 * client would parse the body as JSON, or where a plain link would arrive without the token.
 */
export async function authenticatedFetch(url: string, init?: RequestInit): Promise<Response> {
  const token =
    typeof OpenAPI.TOKEN === "function"
      ? await OpenAPI.TOKEN({} as Parameters<typeof OpenAPI.TOKEN>[0])
      : OpenAPI.TOKEN;

  const absoluteUrl = url.startsWith("/") ? `${OpenAPI.BASE}${url}` : url;

  const response = await fetch(absoluteUrl, {
    ...init,
    headers: {
      ...init?.headers,
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
  });

  if (!response.ok) throw new Error(await describeFailure(response));

  return response;
}

/**
 * Saves a protected URL to disk under the given name.
 *
 * Through fetch rather than a link because the endpoint wants the token, which means the body
 * passes through memory on its way to the download. Browsers spill a large blob to disk on
 * their own, so this holds for a large package file as well as for a readme.
 */
export async function downloadFile(url: string, fileName: string): Promise<void> {
  const blob = await (await authenticatedFetch(url)).blob();
  const objectUrl = URL.createObjectURL(blob);

  const anchor = document.createElement("a");
  anchor.href = objectUrl;
  anchor.download = fileName;
  anchor.click();

  URL.revokeObjectURL(objectUrl);
}

/**
 * The server's own message where there is one, so a refused request says why rather than
 * showing a status code.
 */
async function describeFailure(response: Response): Promise<string> {
  try {
    const body: unknown = await response.json();
    if (body && typeof body === "object" && "error" in body && typeof body.error === "string")
      return body.error;
  } catch {
    // Not JSON, or no body at all.
  }

  return `HTTP ${response.status}`;
}
