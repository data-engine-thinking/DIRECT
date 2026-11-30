using IntegrationTests.Infrastructure;

namespace IntegrationTests.Tests.StoredProcedureTests;

[TestClass]
public class OmdRunModuleTests : BaseTestContainer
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
  /// Regression: running a module code that does not exist (with auto-registration off) failed
  /// without leaving any trace in the log tables - no module instance exists for it, and the only
  /// event log write sat in the CATCH block, which a soft failure never reaches. The failure must
  /// be visible in omd.EVENT_LOG, naming the module code.
  /// </summary>
  [TestMethod]
  public async Task RunModule_UnknownModuleCode_WritesAnEventLogEntry()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);

    // The default is auto-registration, which would create the module instead of failing.
    await conn.ExecuteAsync(
      "UPDATE [omd_metadata].[FRAMEWORK_METADATA] SET [VALUE] = 'N' WHERE [CODE] = 'AUTO_REGISTER_MODULES';");

    var parameters = new DynamicParameters();
    parameters.Add("@ModuleCode", "m_DOES_NOT_EXIST");
    parameters.Add("@Debug", "N");
    parameters.Add("@SuccessIndicator", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: 1);
    parameters.Add("@MessageLog", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: -1);

    await conn.ExecuteAsync(
      "EXEC [omd].[RunModule] @ModuleCode = @ModuleCode, @Debug = @Debug, @SuccessIndicator = @SuccessIndicator OUTPUT, @MessageLog = @MessageLog OUTPUT",
      parameters);

    var successIndicator = parameters.Get<string>("@SuccessIndicator");
    Assert.AreEqual("N", successIndicator);

    var eventCount = await conn.ExecuteScalarAsync<int>(
      "SELECT COUNT(*) FROM [omd].[EVENT_LOG] WHERE [EVENT_DETAIL] LIKE '%m_DOES_NOT_EXIST%';");

    Assert.IsTrue(eventCount > 0, "A failed run of an unknown module code must appear in omd.EVENT_LOG.");

    var eventDetail = await conn.ExecuteScalarAsync<string>(
      "SELECT TOP 1 [EVENT_DETAIL] FROM [omd].[EVENT_LOG] WHERE [EVENT_DETAIL] LIKE '%m_DOES_NOT_EXIST%' ORDER BY [EVENT_ID] DESC;");
    StringAssert.Contains(eventDetail, "is not registered in [omd].[MODULE], so there is nothing to run.",
      "The event log must say why the module could not run, not only that no module instance was registered.");

    var messageLog = parameters.Get<string>("@MessageLog");
    StringAssert.Contains(messageLog, "is not registered in [omd].[MODULE]");
    Assert.IsFalse(messageLog.Contains("The executable code retrieved is", StringComparison.Ordinal),
      "An unknown module code must be reported before an (empty) executable code is retrieved.");
  }

  /// <summary>
  /// With auto-registration on (the default), an unknown Module Code without a @Query has nothing to
  /// run either. It must fail with the same clear reason instead of attempting a registration.
  /// </summary>
  [TestMethod]
  public async Task RunModule_UnknownModuleCodeWithAutoRegistration_ReportsThatItIsNotRegistered()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);

    var parameters = new DynamicParameters();
    parameters.Add("@ModuleCode", "m_DOES_NOT_EXIST_EITHER");
    parameters.Add("@Debug", "N");
    parameters.Add("@SuccessIndicator", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: 1);
    parameters.Add("@MessageLog", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: -1);

    await conn.ExecuteAsync(
      "EXEC [omd].[RunModule] @ModuleCode = @ModuleCode, @Debug = @Debug, @SuccessIndicator = @SuccessIndicator OUTPUT, @MessageLog = @MessageLog OUTPUT",
      parameters);

    Assert.AreEqual("N", parameters.Get<string>("@SuccessIndicator"));
    StringAssert.Contains(parameters.Get<string>("@MessageLog"), "is not registered in [omd].[MODULE], so there is nothing to run.");

    var registered = await conn.ExecuteScalarAsync<int>(
      "SELECT COUNT(*) FROM [omd].[MODULE] WHERE [MODULE_CODE] = N'm_DOES_NOT_EXIST_EITHER';");
    Assert.AreEqual(0, registered, "An unknown Module Code without code to run must not be registered.");
  }

  /// <summary>
  /// A Module registered without a target data object carries the 'N/A' marker. After a failed run, the next
  /// run rolls back first; that rollback has nothing to delete and must not run a DELETE against a table called
  /// 'N/A'. The next run must fail for the same reason as the first one: the code it executes.
  /// </summary>
  [TestMethod]
  public async Task RunModule_RerunAfterFailureWithoutTargetDataObject_FailsOnTheCodeAgain()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);
    await conn.ExecuteAsync(
      "EXEC [omd].[RegisterModule] @ModuleCode = N'm_FAILS_WITHOUT_TARGET', @ModuleAreaCode = N'STG', @Executable = N'SELECT 1/0';");

    for (var run = 1; run <= 2; run++)
    {
      var parameters = new DynamicParameters();
      parameters.Add("@SuccessIndicator", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: 1);
      parameters.Add("@MessageLog", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: -1);

      await conn.ExecuteAsync(
        "EXEC [omd].[RunModule] @ModuleCode = N'm_FAILS_WITHOUT_TARGET', @Query = N'SELECT 1/0', @SuccessIndicator = @SuccessIndicator OUTPUT, @MessageLog = @MessageLog OUTPUT",
        parameters);

      Assert.AreEqual("N", parameters.Get<string>("@SuccessIndicator"), $"Run {run} executes a division by zero and must fail.");
    }

    var invalidObjectEvents = await conn.ExecuteScalarAsync<int>(
      "SELECT COUNT(*) FROM [omd].[EVENT_LOG] WHERE [EVENT_DETAIL] LIKE N'%Invalid object name%';");
    Assert.AreEqual(0, invalidObjectEvents, "The rollback must not address a target data object called 'N/A'.");

    var divideByZeroEvents = await conn.ExecuteScalarAsync<int>(
      "SELECT COUNT(*) FROM [omd].[EVENT_LOG] WHERE [EVENT_DETAIL] LIKE N'%Divide by zero%';");
    Assert.AreEqual(2, divideByZeroEvents, "Both runs must fail on the executed code.");
  }

  /// <summary>
  /// With auto-registration on (the default), an unregistered Module Code with a @Query is registered on the
  /// fly in the maintenance area (MAINT), because the area is required and nothing else names one.
  /// </summary>
  [TestMethod]
  public async Task RunModule_UnknownModuleCodeWithQuery_IsAutoRegisteredInTheMaintenanceArea()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);

    var parameters = new DynamicParameters();
    parameters.Add("@SuccessIndicator", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: 1);
    parameters.Add("@MessageLog", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: -1);

    await conn.ExecuteAsync(
      "EXEC [omd].[RunModule] @ModuleCode = N'm_AUTO_REGISTERED', @Query = N'SELECT 1', @SuccessIndicator = @SuccessIndicator OUTPUT, @MessageLog = @MessageLog OUTPUT",
      parameters);

    Assert.AreEqual("Y", parameters.Get<string>("@SuccessIndicator"), parameters.Get<string>("@MessageLog"));

    var areaCode = await conn.ExecuteScalarAsync<string>(
      "SELECT [AREA_CODE] FROM [omd].[MODULE] WHERE [MODULE_CODE] = N'm_AUTO_REGISTERED';");
    Assert.AreEqual("MAINT", areaCode);
  }
}
