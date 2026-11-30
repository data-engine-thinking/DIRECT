namespace IntegrationTests.Tests.StoredProcedureTests;

/// <summary>
/// Integration tests for [omd].[GetConsistencyTimestamp]. Two Modules each load a target from their own
/// source table. Both latest load windows carry changes, as right after a load that brought new data.
/// </summary>
[TestClass]
public class OmdGetConsistencyTimestampTests : BaseTestContainer
{
  private const string SpName = "[omd].[GetConsistencyTimestamp]";
  private const string TableList = "TGT_CONSISTENCY_A,TGT_CONSISTENCY_B";

  private static readonly DateTime FirstLoadEnd = new(2026, 1, 1, 10, 0, 0);
  private static readonly DateTime SecondLoadEnd = new(2026, 1, 1, 10, 5, 0);

  [TestInitialize]
  public async Task TestInitialize()
  {
    await ContainerManager.InitializeAsync();
    await ContainerManager.PopulateDatabaseAsync();
    await ArrangeTwoLoadedSourcesAsync();
  }

  [TestCleanup]
  public async Task TestCleanup()
  {
    await ContainerManager.DisposeAsync();
  }

  /// <summary>
  /// Source A was loaded up to <see cref="FirstLoadEnd"/> and source B up to <see cref="SecondLoadEnd"/>, each by
  /// a succeeded Module Instance whose load window ends at the latest row of its source.
  /// </summary>
  private async Task ArrangeTwoLoadedSourcesAsync()
  {
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);
    await conn.ExecuteAsync(@"
      CREATE TABLE dbo.SRC_CONSISTENCY_A (KEY_VALUE INT NOT NULL, LOAD_DATETIME DATETIME2(7) NOT NULL, MODULE_INSTANCE_ID BIGINT NOT NULL);
      CREATE TABLE dbo.SRC_CONSISTENCY_B (KEY_VALUE INT NOT NULL, LOAD_DATETIME DATETIME2(7) NOT NULL, MODULE_INSTANCE_ID BIGINT NOT NULL);

      INSERT INTO omd.MODULE (MODULE_CODE, MODULE_TYPE, DATA_OBJECT_SOURCE, DATA_OBJECT_TARGET, AREA_CODE, FREQUENCY_CODE, MODULE_DESCRIPTION, ACTIVE_INDICATOR, EXECUTABLE)
      VALUES (N'm_CONSISTENCY_A', N'Ingestion', N'dbo.SRC_CONSISTENCY_A', N'TGT_CONSISTENCY_A', N'STG', N'On-demand', N'Consistency test module A', 'Y', N'SELECT 1'),
             (N'm_CONSISTENCY_B', N'Ingestion', N'dbo.SRC_CONSISTENCY_B', N'TGT_CONSISTENCY_B', N'STG', N'On-demand', N'Consistency test module B', 'Y', N'SELECT 1');

      INSERT INTO omd.MODULE_INSTANCE (MODULE_ID, BATCH_INSTANCE_ID, START_TIMESTAMP, END_TIMESTAMP, INTERNAL_PROCESSING_CODE, NEXT_RUN_STATUS_CODE, EXECUTION_STATUS_CODE)
      SELECT MODULE_ID, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), N'Proceed', N'Proceed', N'Succeeded'
      FROM omd.MODULE
      WHERE MODULE_CODE IN (N'm_CONSISTENCY_A', N'm_CONSISTENCY_B');

      INSERT INTO dbo.SRC_CONSISTENCY_A (KEY_VALUE, LOAD_DATETIME, MODULE_INSTANCE_ID)
      SELECT 1, @FirstLoadEnd, mi.MODULE_INSTANCE_ID
      FROM omd.MODULE_INSTANCE mi JOIN omd.MODULE m ON m.MODULE_ID = mi.MODULE_ID
      WHERE m.MODULE_CODE = N'm_CONSISTENCY_A';

      INSERT INTO dbo.SRC_CONSISTENCY_B (KEY_VALUE, LOAD_DATETIME, MODULE_INSTANCE_ID)
      SELECT 1, @SecondLoadEnd, mi.MODULE_INSTANCE_ID
      FROM omd.MODULE_INSTANCE mi JOIN omd.MODULE m ON m.MODULE_ID = mi.MODULE_ID
      WHERE m.MODULE_CODE = N'm_CONSISTENCY_B';

      INSERT INTO omd.SOURCE_CONTROL (MODULE_ID, MODULE_INSTANCE_ID, START_VALUE, END_VALUE)
      SELECT mi.MODULE_ID, mi.MODULE_INSTANCE_ID, N'1900-01-01 00:00:00.0000000',
             CONVERT(NVARCHAR(100), CASE m.MODULE_CODE WHEN N'm_CONSISTENCY_A' THEN @FirstLoadEnd ELSE @SecondLoadEnd END, 121)
      FROM omd.MODULE_INSTANCE mi JOIN omd.MODULE m ON m.MODULE_ID = mi.MODULE_ID
      WHERE m.MODULE_CODE IN (N'm_CONSISTENCY_A', N'm_CONSISTENCY_B');",
      new { FirstLoadEnd, SecondLoadEnd });
  }

  private static async Task<(int ReturnCode, DateTime? ConsistencyDateTime, string? SuccessIndicator)> GetConsistencyTimestampAsync(SqlConnection conn)
  {
    var parameters = new DynamicParameters();
    parameters.Add("@TableList", TableList, dbType: System.Data.DbType.String, size: -1);
    parameters.Add("@ConsistencyDateTime", dbType: System.Data.DbType.DateTime2, direction: System.Data.ParameterDirection.Output);
    parameters.Add("@SuccessIndicator", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: 1);
    parameters.Add("@MessageLog", dbType: System.Data.DbType.String, direction: System.Data.ParameterDirection.Output, size: -1);
    parameters.Add("@ReturnCode", dbType: System.Data.DbType.Int32, direction: System.Data.ParameterDirection.ReturnValue);

    await conn.ExecuteAsync(SpName, parameters, commandType: System.Data.CommandType.StoredProcedure);

    return (
      parameters.Get<int>("@ReturnCode"),
      parameters.Get<DateTime?>("@ConsistencyDateTime"),
      parameters.Get<string?>("@SuccessIndicator"));
  }

  [TestMethod]
  public async Task OmdGetConsistencyTimestamp_ReturnsLatestWindowEnd_WhenEverySourceIsFullyLoaded()
  {
    // Arrange
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);

    // Act
    var (returnCode, consistencyDateTime, successIndicator) = await GetConsistencyTimestampAsync(conn);

    // Assert
    Assert.AreEqual(0, returnCode, "Stored procedure should return 0 on success.");
    Assert.AreEqual("Y", successIndicator);
    Assert.AreEqual(SecondLoadEnd, consistencyDateTime,
      "Both sources are fully loaded, so all data up to the latest load window end is consistent; the earlier window end of source A must not hold it back.");
  }

  [TestMethod]
  public async Task OmdGetConsistencyTimestamp_ReturnsLaggingWindowEnd_WhenASourceHasOutstandingRows()
  {
    // Arrange: source A receives a row after its latest load window, which has not been processed yet.
    using var conn = new SqlConnection(ContainerManager.DirectConnectionString);
    await conn.ExecuteAsync(@"
      INSERT INTO dbo.SRC_CONSISTENCY_A (KEY_VALUE, LOAD_DATETIME, MODULE_INSTANCE_ID)
      SELECT 2, DATEADD(MINUTE, 10, @FirstLoadEnd), MAX(MODULE_INSTANCE_ID)
      FROM dbo.SRC_CONSISTENCY_A;",
      new { FirstLoadEnd });

    // Act
    var (returnCode, consistencyDateTime, successIndicator) = await GetConsistencyTimestampAsync(conn);

    // Assert
    Assert.AreEqual(0, returnCode, "Stored procedure should return 0 on success.");
    Assert.AreEqual("Y", successIndicator);
    Assert.AreEqual(FirstLoadEnd, consistencyDateTime,
      "Source A has outstanding rows, so its load window end is the consistency timestamp.");
  }
}

// See references for test to code for assistants
// See: Direct_Framework\Stored Procedures\omd.GetConsistencyTimestamp.sql
