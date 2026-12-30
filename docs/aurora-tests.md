# Aurora tests

The Aurora tests run the persistence test suites against Amazon Aurora MySQL and Aurora PostgreSQL clusters. The clusters exist only while a test run is in progress.

## When the tests run

The [Aurora tests workflow](../.github/workflows/aurora.yml) runs:

- as part of the release workflow, on every pushed version tag; the release can't be deployed to production until the tests pass
- every Sunday at 22:00 UTC, on `master`
- on manual dispatch, on any branch

The `aurora_tests` concurrency group allows only one run of the workflow at a time, because all runs deploy the same stack.

## Excluded tests

The workflow sets `RUNNING_ON_AURORA`, which excludes `When_publishing` and `When_publishing_with_outbox` from the MySQL and PostgreSQL acceptance tests. These tests must finish in 10 seconds, and the latency to the Aurora clusters makes them time out. The CI workflow still runs them.

They can be added back with NServiceBus 10.3.0, which [removes that limit](https://github.com/Particular/NServiceBus/pull/8096).

## How a run works

1. The workflow signs in to AWS with the role in the `AURORA_CI_ROLE` secret, using GitHub OIDC.
2. It runs `cdk destroy` to delete an `AuroraTestInfrastructure` stack that an earlier run did not delete.
3. It runs `cdk deploy` on the [`AuroraSetup`](../src/AuroraSetup) project. The project defines a VPC with public subnets, a security group that is open on ports 3306 and 5432, and one Aurora MySQL and one Aurora PostgreSQL cluster.
4. It reads the database credentials from the two Secrets Manager secrets whose ARNs the stack outputs, and writes the connection strings to the environment variables that the tests read.
5. It creates the `nservicebus` database on the MySQL cluster and runs the tests.
6. It runs `cdk destroy` to delete the stack, even when an earlier step failed.

## Restricted CDK bootstrap

The stack uses a dedicated CDK bootstrap with the qualifier `aurora-ci`. CloudFormation deploys the stack with the `aurora-ci` execution role, not with an administrator role. That role allows only the actions and resource names that the stack needs. Its policy is managed in the AWS account, not in this repository.

The policy constrains the stack in these ways:

- Secrets Manager secrets must have names that start with `aurora_`. CloudFormation-generated secret names do not match, and the deploy fails with `AccessDenied` on `secretsmanager:CreateSecret`.
- IAM roles must have names that start with `AuroraTestInfrastructure-`. The stack creates no IAM roles, but a construct that adds a custom resource, such as a Lambda-backed one, creates a role whose name CloudFormation derives from the stack name.
- A resource type that the stack does not use yet needs a policy change in the AWS account before the stack can deploy it.

The role in `AURORA_CI_ROLE`, which the workflow uses to read the credentials, has its own restriction. It can read only secrets whose names match `aurora_mysql_secrets-*` or `aurora_postgres_secrets-*`.

`AuroraSetup` names the secrets `aurora_mysql_secrets-<suffix>` and `aurora_postgres_secrets-<suffix>`, where `<suffix>` is the first segment of the stack ID's UUID. These names satisfy both roles and are unique per stack.

When a change to `AuroraSetup` adds a resource or changes a resource name, check it against both roles, and ask the account owner to update the policies before merging if needed. The IAM policy simulator (`aws iam simulate-principal-policy`) checks one action on one resource ARN for a role.

## Leftover resources

The secrets are unique per stack, so secrets that an earlier stack left behind do not block a deploy. A stack that ends in `DELETE_FAILED`, or that someone deleted while retaining resources, can leave clusters running. They cost money until someone deletes them. The [AuroraSetup README](../src/AuroraSetup/README.md#troubleshooting) describes how to find and fix them.

## Running the stack locally

The [AuroraSetup README](../src/AuroraSetup/README.md) describes how to deploy and destroy the stack. The stack name `AuroraTestInfrastructure` is reserved for CI.
