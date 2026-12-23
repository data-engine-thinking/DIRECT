using IntegrationTests.Infrastructure;

namespace IntegrationTests.Tests.StoredProcedureTests;

/// <summary>
/// Regression: omd.RegisterBatch and omd.RegisterModule reported success for an existing Batch or Module
/// without saving the new attribute values, because the comparison that decides on the update missed the change.
/// </summary>
[TestClass]
public class OmdRegisterTests : BaseTestContainer
{
  [TestInitialize]
  public async Task TestInitialize()
  {
    await ContainerManager.InitializeAsync();
  }

  [TestCleanup]
  public async Task TestCleanup()
  {
    await ContainerManager.DisposeAsync();
  }

  /// <summary>
  /// A NULL parameter made the incoming checksum NULL, so nothing was updated. A NULL parameter keeps the
  /// current value, and the other attributes are saved. An empty string clears a value.
  /// </summary>
  [TestMethod]
  public async Task RegisterBatch_ExistingBatchWithNullParameter_UpdatesTheOtherAttributes()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);
    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterBatch] @BatchCode = N'b_REGISTER', @BatchType = N'Ingestion', @BatchDescription = N'Old';");

    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterBatch] @BatchCode = N'b_REGISTER', @BatchDescription = N'New', @BatchActiveIndicator = 'N';");
    Assert.AreEqual("Ingestion|On-demand|New|Y", await GetBatchAsync(conn));

    await conn.ExecuteAsync("EXEC [omd].[RegisterBatch] @BatchCode = N'b_REGISTER';");
    Assert.AreEqual("Ingestion|On-demand|New|Y", await GetBatchAsync(conn), "Only the code: nothing changes.");

    await conn.ExecuteAsync("EXEC [omd].[RegisterBatch] @BatchCode = N'b_REGISTER', @BatchDescription = N'';");
    Assert.AreEqual("Ingestion|On-demand||Y", await GetBatchAsync(conn), "An empty string clears the description.");
  }

  /// <summary>
  /// As for a Batch. A Module parameter that is left out takes its default, so only an explicit NULL keeps a value.
  /// </summary>
  [TestMethod]
  public async Task RegisterModule_ExistingModuleWithNullParameter_UpdatesTheOtherAttributes()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);
    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterModule] @ModuleCode = N'm_REGISTER', @ModuleAreaCode = N'STG', @ModuleDescription = N'Old', @Executable = N'SELECT 1';");

    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterModule] @ModuleCode = N'm_REGISTER', @ModuleAreaCode = NULL, @ModuleDescription = NULL, @Executable = N'SELECT 2', @ModuleActiveIndicator = 'N';");
    Assert.AreEqual("SQL|STG|Old|SELECT 2|Y", await GetModuleAsync(conn));

    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterModule] @ModuleCode = N'm_REGISTER', @ModuleAreaCode = N'INT', @Executable = N'SELECT 2';");
    Assert.AreEqual("SQL|INT||SELECT 2|Y", await GetModuleAsync(conn), "A parameter that is left out takes its default.");
  }

  /// <summary>
  /// The attributes were concatenated for the comparison, which cut them off at 4000 characters.
  /// </summary>
  [TestMethod]
  public async Task Register_ChangeAtTheEndOfALongDescription_IsSaved()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);
    foreach (var lastCharacter in new[] { "A", "B" })
    {
      var description = new string('x', 3999) + lastCharacter;

      await conn.ExecuteAsync(
        "EXEC [omd].[RegisterBatch] @BatchCode = N'b_LONG', @BatchType = N'Ingestion', @BatchDescription = @description;",
        new { description });
      await conn.ExecuteAsync(
        "EXEC [omd].[RegisterModule] @ModuleCode = N'm_LONG', @ModuleAreaCode = N'STG', @ModuleDescription = @description;",
        new { description });

      Assert.AreEqual(description, await conn.ExecuteScalarAsync<string>(
        "SELECT [BATCH_DESCRIPTION] FROM [omd].[BATCH] WHERE [BATCH_CODE] = N'b_LONG';"));
      Assert.AreEqual(description, await conn.ExecuteScalarAsync<string>(
        "SELECT [MODULE_DESCRIPTION] FROM [omd].[MODULE] WHERE [MODULE_CODE] = N'm_LONG';"));
    }
  }

  /// <summary>
  /// The comparison read a stored NULL as 'N/A', so it did not see a change from NULL to 'N/A'.
  /// </summary>
  [TestMethod]
  public async Task RegisterModule_StoredNullToNotApplicable_IsSaved()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);
    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterModule] @ModuleCode = N'm_NULL', @ModuleAreaCode = N'STG', @ModuleTargetDataObject = NULL;");

    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterModule] @ModuleCode = N'm_NULL', @ModuleAreaCode = N'STG', @ModuleTargetDataObject = N'N/A';");

    Assert.AreEqual("N/A", await conn.ExecuteScalarAsync<string>(
      "SELECT [DATA_OBJECT_TARGET] FROM [omd].[MODULE] WHERE [MODULE_CODE] = N'm_NULL';"));
  }

  private static async Task<string?> GetBatchAsync(SqlConnection conn) =>
    await conn.ExecuteScalarAsync<string>(
      "SELECT CONCAT([BATCH_TYPE], '|', [FREQUENCY_CODE], '|', [BATCH_DESCRIPTION], '|', [ACTIVE_INDICATOR]) FROM [omd].[BATCH] WHERE [BATCH_CODE] = N'b_REGISTER';");

  private static async Task<string?> GetModuleAsync(SqlConnection conn) =>
    await conn.ExecuteScalarAsync<string>(
      "SELECT CONCAT([MODULE_TYPE], '|', [AREA_CODE], '|', [MODULE_DESCRIPTION], '|', [EXECUTABLE], '|', [ACTIVE_INDICATOR]) FROM [omd].[MODULE] WHERE [MODULE_CODE] = N'm_REGISTER';");
}
