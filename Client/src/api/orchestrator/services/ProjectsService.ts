// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/* generated using openapi-typescript-codegen -- do not edit */
/* istanbul ignore file */
/* tslint:disable */
/* eslint-disable */
import type { ApplyBlueprintRequest } from '../models/ApplyBlueprintRequest';
import type { BlueprintPlan } from '../models/BlueprintPlan';
import type { BlueprintRequest } from '../models/BlueprintRequest';
import type { BlueprintRunDTO } from '../models/BlueprintRunDTO';
import type { OperationDTO } from '../models/OperationDTO';
import type { ProjectDTO } from '../models/ProjectDTO';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class ProjectsService {
    /**
     * Plan a blueprint.
     * Says per package whether it would be installed, updated or left alone, which problems stand in the way (registry, ownership, version rules, missing values), and which stacks of the project the blueprint no longer lists.
     * @param name
     * @param requestBody
     * @returns BlueprintPlan The plan.
     * @throws ApiError
     */
    public static planBlueprint(
        name: string,
        requestBody: BlueprintRequest,
    ): CancelablePromise<BlueprintPlan> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/projects/{name}/plan',
            path: {
                'name': name,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `The blueprint is not valid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Apply a blueprint.
     * Installs and updates the packages of the blueprint, step by step, packages in a step side by side. Every stack that changes is backed up first; if one package fails, new stacks are removed and updated ones restored. Unchanged packages are left alone. Stacks the blueprint no longer lists are only reported, unless prune is set.
     * @param name
     * @param requestBody
     * @returns OperationDTO The run was accepted.
     * @throws ApiError
     */
    public static applyBlueprint(
        name: string,
        requestBody: ApplyBlueprintRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/projects/{name}/runs',
            path: {
                'name': name,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `The blueprint is not valid, or the plan has problems; the message lists them.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `An operation is running on a stack the run touches.`,
            },
        });
    }
    /**
     * List the blueprint runs of a project.
     * @param name
     * @returns BlueprintRunDTO Success
     * @throws ApiError
     */
    public static listBlueprintRuns(
        name: string,
    ): CancelablePromise<Array<BlueprintRunDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/projects/{name}/runs',
            path: {
                'name': name,
            },
            errors: {
                401: `Unauthorized`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * List projects.
     * @returns ProjectDTO Success
     * @throws ApiError
     */
    public static listProjects(): CancelablePromise<Array<ProjectDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/projects',
            errors: {
                401: `Unauthorized`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Get a project.
     * @param name
     * @returns ProjectDTO The project.
     * @throws ApiError
     */
    public static getProject(
        name: string,
    ): CancelablePromise<ProjectDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/projects/{name}',
            path: {
                'name': name,
            },
            errors: {
                401: `Unauthorized`,
                403: `Forbidden`,
                404: `There is no such project.`,
            },
        });
    }
    /**
     * Export a project as blueprint.
     * The steps of the last applied blueprint, with the versions and values that actually run. Stacks of the project that the blueprint does not list come last. Secrets are not included.
     * @param name
     * @returns any The blueprint as YAML.
     * @throws ApiError
     */
    public static exportProjectBlueprint(
        name: string,
    ): CancelablePromise<any> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/projects/{name}/blueprint',
            path: {
                'name': name,
            },
            errors: {
                401: `Unauthorized`,
                403: `Forbidden`,
                404: `There is no such project.`,
            },
        });
    }
    /**
     * Get a blueprint run.
     * @param name
     * @param runId
     * @returns BlueprintRunDTO The run.
     * @throws ApiError
     */
    public static getBlueprintRun(
        name: string,
        runId: string,
    ): CancelablePromise<BlueprintRunDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/projects/{name}/runs/{runId}',
            path: {
                'name': name,
                'runId': runId,
            },
            errors: {
                401: `Unauthorized`,
                403: `Forbidden`,
                404: `There is no such run.`,
            },
        });
    }
}
