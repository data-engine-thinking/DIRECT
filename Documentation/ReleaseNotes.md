# Release Notes

## Release 2.2.6 (unreleased)

This release makes registering an existing Batch or Module again save every changed attribute. The repository database schema is unchanged, so no migration is needed.

Changes:

* Fixed: `omd.RegisterBatch` and `omd.RegisterModule` reported success without saving the changes when one of the attributes was NULL. The checksum of the incoming values was then NULL, which never compares as different. `@BatchType` and `@BatchDescription` default to NULL, so for example registering an existing Batch with only a new description did nothing. A parameter that is NULL now keeps the current value and the other attributes are updated. Pass an empty string to clear a value. As before, a parameter that is left out of `omd.RegisterModule` takes its default, which is not NULL.
* Fixed: the same procedures missed a change beyond the first 4000 characters of the combined attributes, for example near the end of a long description, and a change from NULL to `N/A`. Covered by new integration tests.

## Release 2.2.5

This release makes the consistency timestamp independent of whether the latest load windows brought new data, and tidies up how `omd.RunModule` reports a Module that is not registered or that failed before. The repository database schema is unchanged, so no migration is needed.

Changes:

* Fixed: `omd.GetConsistencyTimestamp` treated every logical source group whose latest load window had changes as still catching up, without looking at the source. Straight after a load that brought data, each source is typically complete up to its own load window end, yet the earliest window end of all sources was returned. Snapshots taken at that moment left out the rows that other sources had loaded moments later; a Point-In-Time table on a Link could even end up empty. The result only became complete after a later cycle without changes. The procedure now checks every logical source group for outstanding rows beyond its load window (when `@SourceDataLookupIndicator` is `Y`, the default), uses the earliest window end of the groups that still lag behind, and the latest window end when none does. With `@SourceDataLookupIndicator = 'N'` the behaviour is unchanged. Covered by new integration tests.
* `omd.RunModule` stops with a clear message when the Module Code is not registered in `omd.MODULE` and cannot be auto-registered (auto-registration is off, or no `@Query` provides the code to run): ''Module Code 'X' is not registered in [omd].[MODULE], so there is nothing to run.'' The same message is written to `omd.EVENT_LOG`, instead of the earlier generic ''Failed to register a module instance''. The debug output no longer names a non-existent `@BModuleCode` parameter.
* Fixed: the rollback in `omd.ModuleEvaluation` compared the bracketed target name (`[N/A]`) with the 'no target' marker `N/A`, so it never matched. A rerun of a failed Module registered without a target data object then ran `DELETE FROM [N/A]` and failed with ''Invalid object name 'N/A''' instead of running the Module again. The rollback now skips Modules without a target data object, so the rerun fails or succeeds on its own code.
* Fixed: auto-registration (`AUTO_REGISTER_MODULES`, on by default) never worked. `omd.RegisterModule` reported a failure for every newly created Module (`@SuccessIndicator` was only set for an existing one), and `omd.CreateModuleInstance` passed no area, which is required. A Module that is auto-registered from `omd.RunModule` with a `@Query` is now created in the maintenance area (`MAINT`) and runs.
* `omd.PrintLog` prints keys of up to 40 characters on one line, so longer keys such as the column name in a debug print are no longer wrapped.
* The framework version is 2.2.5 (`DIRECT_VERSION` in `omd_metadata.FRAMEWORK_METADATA`).

## Release 2.2.4

This release makes the standard Fabric pipelines close a Batch or Module cleanly when no Module proceeds. The repository database schema is unchanged, so no migration is needed.

Changes:

* Fixed: a Fabric Script activity drops a result set that holds no rows, so when no Module proceeds - an aborted or cancelled evaluation, or a Batch opened while no Modules are registered yet - the `Close Batch` and `Close Module` activities crashed on an empty `resultSets` array and left the Batch Instance open as `Executing`, which in turn aborted every following run of the same Batch. The `ModuleResults` expression now reports an empty result list, which the close scripts already handle: the Batch closes from the instance statuses, and a Module without a reported result closes as a Failure with a clear event detail.
* The framework version is 2.2.4 (`DIRECT_VERSION` in `omd_metadata.FRAMEWORK_METADATA`).

## Release 2.2.3

This release makes the standard Fabric pipelines openable in the Fabric portal editor. The repository database schema is unchanged, so no migration is needed.

Changes:

* `Deploy-DirectFabric.ps1` substitutes the literal connection ids of the workspace into the pipelines' connection references at deployment. The shipped pipeline definitions keep the Variable Library expressions (the runtime accepts either), but the portal editor requires a literal connection id and failed to open the deployed pipelines (''TypeError: toLowerCase is not a function''). Everything else keeps resolving through the Variable Library. Workspaces that take `fabric/items` as a Git folder still carry the expression form and are affected by the editor limitation.
* Fixed: `omd_reporting.vw_MODULE_FAILURES` compared the execution status against the legacy code ''F'' while the framework records ''Failed'', so the view never showed any failure. It now reports failed Module runs of the last three months.
* The framework version is 2.2.3 (`DIRECT_VERSION` in `omd_metadata.FRAMEWORK_METADATA`).

## Release 2.2.2

This release removes the legacy `LND` landing area code from the reference data. `LDA` is the landing area code since release 2.2.1, matching the current samples. The seed merge never deletes rows, so databases that already carry `LND` keep it; only fresh deployments start without it. The repository database schema is unchanged, so no migration is needed.

Changes:

* The area reference data (`omd_metadata.AREA`, and the Snowflake edition's reference data) no longer seeds `LND`. A solution that still names its landing area `LND` keeps working against an existing database, and registers against a fresh one after adding the row back manually.
* The framework version is 2.2.2 (`DIRECT_VERSION` in `omd_metadata.FRAMEWORK_METADATA`).

## Release 2.2.1

This release adds the `LDA` landing area code to the reference data and makes failed Module runs without a Module Instance visible in the event log. The repository database schema is unchanged, so no migration is needed.

Changes:

* The area reference data (`omd_metadata.AREA`, and the Snowflake edition's reference data) now seeds `LDA` in the Staging layer next to `LND`, for solutions that name their landing area `LDA`. Without it, registering such a solution's Modules failed with a foreign key violation on `FK_OMD_MODULE_OMD_METADATA_AREA`.
* Fixed: `omd.RunModule` wrote to `omd.EVENT_LOG` only from its error handler, which a soft failure never reaches. A failed run without a Module Instance - such as a Module code that does not exist while `AUTO_REGISTER_MODULES` is off - therefore left no trace in the log tables. The failure path now records the specific reason in the event log first, and the message names the Module code. Covered by a new integration regression test.
* The framework version is 2.2.1 (`DIRECT_VERSION` in `omd_metadata.FRAMEWORK_METADATA`).

## Release 2.2.0

This release adds support for external orchestration: an orchestrator outside the repository database (for example a Microsoft Fabric Data Factory pipeline) opens and closes the instances of a whole Batch with two calls, and runs the code on the target engine itself. The repository database schema is unchanged, so no migration is needed.

Changes:

* New procedure `omd.CreateBatchModuleInstances`: creates and evaluates a Batch Instance and the Module Instances of all active Modules in the Batch, in sequence, and returns one row per Module with the Module Instance Id, the executable, the previous load window end value, the Internal Processing Status Code, the rollback statement to run on the target engine (when applicable) and, for configurable Module Types, a consistency timestamp. Nothing is executed. With `@ReturnResultSet = 'N'` the rows are returned as a JSON array in the output parameter `@ResultJson` instead of a result set. With `@IncludeChildBatches = 'Y'` the active child Batches are opened as well, recursively and in sequence after the Modules of the Batch itself (the order of `omd.RunBatch`); the output parameter `@BatchInstancesJson` lists the Batch Instances that were created. A Batch that cannot be fully opened fails the Module and Batch Instances it did open.
* New procedure `omd.EndBatchModuleInstances` (with `@IncludeChildBatches = 'Y'` it also closes the child Batch Instances from the deepest level up; a failed Module or child Batch Instance fails its Batch Instance, the output parameter `@FailedBatchCount` reports the failed child Batch Instances): closes the Module Instances of a Batch Instance from a JSON array of results reported by the orchestrator (event, load window, row counts, failure detail), fails Module Instances that were left executing without a result, and closes the Batch Instance with `Success` or `Failure`.
* New view `omd_processing.vw_BATCH_HIERARCHY`: parent and child Batch codes with their sequence, for orchestrators that run the child Batches of a parent Batch.
* `omd.ModuleEvaluation` has a new parameter `@ExecuteRollbackIndicator` (default `Y`). With `N` the rollback statement for the target data object is not executed but returned in the new output parameter `@RollbackStatement`, for execution on the engine that holds the data. The Source Control rollback still happens in the repository.
* `omd.GetConsistencyTimestamp` has a new parameter `@SourceDataLookupIndicator` (default `Y`). With `N` the procedure uses repository information only and does not query the source tables, which allows it to run when the data lives in another database or engine.
* New `fabric` folder with the standard Microsoft Fabric pipelines `DIRECT Run Batch` (a Batch with all its child Batches, in three activity runs) and `DIRECT Run Module`, a Variable Library definition, deployment scripts and a README. The pipelines use the procedures above against a DIRECT repository in a SQL database in Fabric and run the Module executables on a Fabric Warehouse.
* New `snowflake` folder with the Snowflake edition of the framework: the repository schemas, tables, views and procedures in Snowflake Scripting (`Direct_Snowflake.sql`, built from the files in `snowflake/sql`), Batch and Module registration, instance creation and evaluation, `RUN_MODULE` and `RUN_BATCH` for running registered executables in sequence with the child Batches, a serverless Task per Batch as queue, deployment and run scripts, a regression test suite and a README.
* Fixed: `omd.BatchEvaluation` built an invalid `IN ((1,2))` list in the partial rollback branch, which failed every Batch run after two failed Batch Instances.
* Fixed: the post-deployment seed of `omd.MODULE_INSTANCE` merged on `BATCH_INSTANCE_ID` instead of `MODULE_INSTANCE_ID`, which overwrote every Module Instance that ran outside a Batch on each deployment.
* Fixed: `omd.ModuleEvaluation` quoted an already quoted `DATA_OBJECT_TARGET` in the rollback statement.
* The framework version is 2.2.0 (`DIRECT_VERSION` in `omd_metadata.FRAMEWORK_METADATA`).

## Release 2.1.0

Changes:

* `BATCH_CODE`, `MODULE_CODE` and `PARAMETER_CODE` has changed data type to `NVARCHAR(500)` to allow indexing.
* SOURCE_CONTROL code has been aligned with the agnostic string format  
  Values are stored as `NVARCHAR(100)` in the table
* Several tables have had their column names updated to adhere to the naming convention
  * tba is called tba
  * and so on
* stored procedures `omd.CreateBatchInstance` and `omd.CreateModuleInstance` now returns the start time inserted into the database as well as the instance id. This can be used in external orchestration scenarios to align the data processing with the batch start timestamp
* `omd.FRAMEWORK_METADATA` column `ACTIVE_INDICATOR` is non-nullable, migration is defaulting any existing null values to `N`
* `omd.FRAMEWORK_METADATA` has some extra helpers, used in the stored procedures:  
  * tba
  