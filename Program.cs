using StackExchange.Redis;
using Azure.Identity;
using Azure.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

/*
 * CONFIGURATION REQUIRED BEFORE USE:
 * 
 * For Managed Identity Authentication:
 * 1. Replace "YOUR_AZURE_AD_OBJECT_ID_HERE" with your actual Azure AD Object ID
 * 2. Replace "youruser@yourdomain.com" with your actual User Principal Name
 * 3. Ensure your Azure AD user has "Data Owner" or "Data Contributor" access policy on the Redis Cache
 * 
 * To find your Azure AD Object ID:
 * - PowerShell: (Get-AzADUser -UserPrincipalName "your-email@domain.com").Id
 * - Azure CLI: az ad user show --id "your-email@domain.com" --query "id" -o tsv
 * 
 * To configure Redis Cache access policies:
 * - In Azure Portal: Redis Cache > Access control > Access policies
 * - Add your Azure AD user with appropriate permissions
 */

/// <summary>
/// Redis Big Key Scanner - Enhanced version with managed identity support and optimized performance.
/// Efficiently scans Redis cache to identify large keys without fetching their entire values.
/// </summary>

class Program
{
    private static int countKey = 0;
    private static readonly SemaphoreSlim semaphore = new SemaphoreSlim(100); // Limit concurrent operations

    static async Task Main(string[] args)
    {
        // Parse command-line arguments or use default values if not provided
        if (args.Length == 0 || args.Length > 4)
        {
            Console.WriteLine("Usage: RedisScanBigKey.exe <redisHostname/connectionString> [authMethod] [bigkeyThreshold] [pageSize]");
            Console.WriteLine();
            Console.WriteLine("Parameters:");
            Console.WriteLine("  redisHostname            - Azure Redis Cache hostname (e.g., myredis.redis.cache.windows.net)");
            Console.WriteLine("                             OR full connection string for legacy authentication");
            Console.WriteLine("  authMethod (optional)    - 'managedidentity' or 'key' (default: managedidentity)");
            Console.WriteLine("  bigkeyThreshold (optional) - Big key threshold in bytes (default: 102400 = 100KB)");
            Console.WriteLine("  pageSize (optional)      - Keys per scan batch (default: 1000)");
            Console.WriteLine();
            Console.WriteLine("Examples:");
            Console.WriteLine("  # Using Managed Identity (recommended):");
            Console.WriteLine("  RedisScanBigKey.exe \"myredis.redis.cache.windows.net\"");
            Console.WriteLine("  RedisScanBigKey.exe \"myredis.redis.cache.windows.net\" \"managedidentity\" 204800 2000");
            Console.WriteLine();
            Console.WriteLine("  # Using connection string (legacy):");
            Console.WriteLine("  RedisScanBigKey.exe \"myredis.redis.cache.windows.net:6380,password=xxx,ssl=True\" \"key\"");
            Console.WriteLine();
            Console.WriteLine("Features:");
            Console.WriteLine("  • Uses MEMORY USAGE command for efficient scanning without fetching values");
            Console.WriteLine("  • Supports all Redis data types (String, Hash, List, Set, SortedSet, etc.)");
            Console.WriteLine("  • Semaphore throttling to prevent server overload");
            Console.WriteLine("  • Progress reporting for large datasets");
            Console.WriteLine("  • Azure AD Managed Identity authentication support");
            return;
        }
        else
        {
            try
            {
                string redisInput = args[0];
                string authMethod = args.Length > 1 ? args[1].ToLower() : "managedidentity";
                long bigkeyThreshold = args.Length > 2 ? long.Parse(args[2]) : 1024 * 100; // 100KB default
                int pageSize = args.Length > 3 ? int.Parse(args[3]) : 1000;
                
                // Determine if this is a hostname or connection string
                bool isConnectionString = redisInput.Contains("password=") || authMethod == "key";
                
                Console.WriteLine("🔗 Step 1: Connecting to Redis...");
                
                if (isConnectionString)
                {
                    Console.WriteLine($"   Using connection string authentication");
                    Console.WriteLine($"   Redis server: {ExtractRedisServerInfo(redisInput)}");
                }
                else
                {
                    Console.WriteLine($"   Using Managed Identity authentication");
                    Console.WriteLine($"   Redis server: {redisInput}");
                }
                
                // Connect to Redis
                ConnectionMultiplexer redis;
                try
                {
                    if (isConnectionString)
                    {
                        // Use traditional connection string
                        redis = await ConnectionMultiplexer.ConnectAsync(redisInput);
                        Console.WriteLine("   Redis connection established with connection string");
                    }
                    else
                    {
                        // Use Managed Identity
                        redis = await ConnectWithManagedIdentity(redisInput);
                        Console.WriteLine("   Redis connection established with Managed Identity");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Failed to connect to Redis: {ex.Message}");
                    throw new Exception($"Redis connection failed: {ex.Message}", ex);
                }
                
                IDatabase db = redis.GetDatabase();
                
                // Test Redis connection
                try
                {
                    await db.PingAsync();
                    Console.WriteLine("✅ Connected to Redis successfully!");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Redis ping failed: {ex.Message}");
                    throw new Exception($"Redis ping failed: {ex.Message}", ex);
                }
                
                Console.WriteLine();
                Console.WriteLine("📊 Step 2: Starting big key scan...");
                Console.WriteLine($"   Big key threshold: {bigkeyThreshold:N0} bytes ({bigkeyThreshold / 1024.0:F1} KB)");
                Console.WriteLine($"   Scan batch size: {pageSize:N0} keys");
                Console.WriteLine();

                int cursor = 0;
                int totalKeysScanned = 0;

                do
                {
                    // Perform a SCAN operation to retrieve a batch of keys
                    var scanResult = (RedisResult[]?)await db.ExecuteAsync("SCAN", cursor.ToString(), "COUNT", pageSize.ToString());
                    
                    if (scanResult == null || scanResult.Length < 2) break;

                    var keysResult = (RedisResult[]?)scanResult[1];
                    if (keysResult == null) break;

                    var keys = keysResult.Select(key => (string?)key).Where(k => k != null).Cast<string>();
                    var keyCount = keys.Count();
                    totalKeysScanned += keyCount;

                    var tasks = new List<Task>();
                    foreach (var keyName in keys)
                    {
                        // Check each key's size asynchronously with semaphore throttling
                        tasks.Add(CheckAndPrintBigKeyAsync(db, keyName, bigkeyThreshold));
                    }
                    // Wait for all key checks to complete
                    await Task.WhenAll(tasks);
                    
                    // Get next cursor - see https://redis.io/docs/manual/keyspace/ for usage of SCAN command
                    cursor = (int)scanResult[0];
                    
                    // Progress reporting
                    Console.WriteLine($"📈 Scanned {totalKeysScanned:N0} keys, found {countKey} big keys (cursor: {cursor})");

                } while (cursor > 0);

                Console.WriteLine();
                Console.WriteLine("🎉 Scan completed!");
                Console.WriteLine($"📊 Total number of keys above the threshold of {bigkeyThreshold:N0} bytes: {countKey}");
                
                //get total number of keys current in the cache
                long totalCount = (long)await db.ExecuteAsync("DBSIZE");
                Console.WriteLine($"📊 Total number of keys in the cache: {totalCount:N0}");
                Console.WriteLine($"📊 Big key percentage: {(totalCount > 0 ? (double)countKey / totalCount * 100 : 0):F2}%");

                redis.Close();
                semaphore.Dispose();
            }
            catch (Exception ex)
            {
                Console.WriteLine();
                Console.WriteLine("❌ === ERROR DETAILS ===");
                Console.WriteLine($"Error Type: {ex.GetType().Name}");
                Console.WriteLine($"Error Message: {ex.Message}");
                
                if (ex.InnerException != null)
                {
                    Console.WriteLine($"Inner Exception: {ex.InnerException.Message}");
                }
                
                Console.WriteLine();
                Console.WriteLine("💡 Common Solutions:");
                Console.WriteLine("   • Check Redis connection string format and credentials");
                Console.WriteLine("   • Ensure network connectivity to Redis service");
                Console.WriteLine("   • Verify Redis server configuration and permissions");
                Console.WriteLine("   • For Managed Identity: ensure proper Azure AD roles are assigned");
                
                Environment.Exit(1);
            }
        }
    }

    static async Task CheckAndPrintBigKeyAsync(IDatabase db, string keyName, long threshold)
    {
        await semaphore.WaitAsync();
        try
        {
            // Use MEMORY USAGE command for more efficient size checking (Redis 4.0+)
            long memoryUsage = 0;
            try
            {
                var memResult = await db.ExecuteAsync("MEMORY", "USAGE", keyName);
                if (!memResult.IsNull)
                {
                    memoryUsage = (long)memResult;
                }
            }
            catch
            {
                // Fallback to type-specific length checking if MEMORY USAGE is not available
                memoryUsage = await GetKeySizeByType(db, keyName);
            }

            // Check if key name or memory usage exceeds threshold
            if (keyName.Length > threshold || memoryUsage > threshold)
            {
                var keyType = await db.KeyTypeAsync(keyName);
                Console.WriteLine($"Big Key {Interlocked.Increment(ref countKey)}: {keyName}, Type: {keyType}, Memory Usage: {memoryUsage} bytes, Key Name Length: {keyName.Length}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"An error occurred while checking key {keyName}: {ex.Message}");
        }
        finally
        {
            semaphore.Release();
        }
    }

    static async Task<long> GetKeySizeByType(IDatabase db, string keyName)
    {
        try
        {
            RedisType keyType = await db.KeyTypeAsync(keyName);
            return keyType switch
            {
                RedisType.String => await db.StringLengthAsync(keyName),
                RedisType.Hash => await db.HashLengthAsync(keyName) * 50, // Approximate size estimation
                RedisType.List => await db.ListLengthAsync(keyName) * 50, // Approximate size estimation
                RedisType.Set => await db.SetLengthAsync(keyName) * 50, // Approximate size estimation
                RedisType.SortedSet => await db.SortedSetLengthAsync(keyName) * 60, // Approximate size estimation
                _ => 0
            };
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Connects to Azure Redis Cache using Azure AD Managed Identity authentication.
    /// Uses optimized approach by trying the known working configuration first.
    /// </summary>
    /// <param name="redisHostname">The Redis Cache hostname without port</param>
    /// <returns>Connected Redis multiplexer instance</returns>
    static async Task<ConnectionMultiplexer> ConnectWithManagedIdentity(string redisHostname)
    {
        Console.WriteLine("   Getting access token from Managed Identity...");
        
        // Create credential that supports multiple Azure authentication methods
        var credential = new DefaultAzureCredential();
        
        try
        {
            // Use the standard Redis scope - this is the most efficient approach
            var tokenRequestContext = new TokenRequestContext(new[] { "https://redis.azure.com/.default" });
            var tokenResponse = await credential.GetTokenAsync(tokenRequestContext);
            
            Console.WriteLine($"   Access token obtained (expires: {tokenResponse.ExpiresOn:yyyy-MM-dd HH:mm:ss})");
            
            // First try the known working format - Azure AD Object ID
            // This avoids unnecessary attempts and improves performance
            // TODO: Replace with your actual Azure AD Object ID from the Redis access policy
            var primaryUserId = "YOUR_AZURE_AD_OBJECT_ID_HERE"; // Azure AD Object ID from access policy
            
            try
            {
                Console.WriteLine($"   Connecting with Azure AD Object ID...");
                
                var configurationOptions = new ConfigurationOptions
                {
                    EndPoints = { $"{redisHostname}:6380" },
                    Ssl = true,
                    AbortOnConnectFail = true,
                    User = primaryUserId,
                    Password = tokenResponse.Token,
                    ConnectTimeout = 8000,
                    SyncTimeout = 8000
                };
                
                var connection = await ConnectionMultiplexer.ConnectAsync(configurationOptions);
                Console.WriteLine($"   ✅ Successfully connected with Azure AD authentication");
                return connection;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"   ❌ Primary authentication failed: {ex.Message.Split('\n')[0]}");
                
                // Fallback: try alternative user formats if primary fails
                var fallbackUserFormats = new[]
                {
                    "youruser@yourdomain.com",  // UPN format - replace with your actual UPN
                    "default",                  // Default user
                    ""                         // Empty username
                };
                
                foreach (string userFormat in fallbackUserFormats)
                {
                    try
                    {
                        Console.WriteLine($"   Trying fallback authentication with: '{userFormat}'");
                        
                        var configurationOptions = new ConfigurationOptions
                        {
                            EndPoints = { $"{redisHostname}:6380" },
                            Ssl = true,
                            AbortOnConnectFail = true,
                            User = userFormat,
                            Password = tokenResponse.Token,
                            ConnectTimeout = 8000,
                            SyncTimeout = 8000
                        };
                        
                        var connection = await ConnectionMultiplexer.ConnectAsync(configurationOptions);
                        Console.WriteLine($"   ✅ Successfully connected with fallback user: '{userFormat}'");
                        return connection;
                    }
                    catch (Exception fallbackEx)
                    {
                        Console.WriteLine($"   ❌ Fallback failed for '{userFormat}': {fallbackEx.Message.Split('\n')[0]}");
                    }
                }
            }
            
            throw new Exception("All authentication methods failed. Verify Azure AD is properly configured on Redis Cache.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"   Managed Identity authentication failed: {ex.Message}");
            throw new Exception($"Managed Identity authentication failed. Ensure Azure AD authentication is enabled on Redis Cache and your identity has the required role.", ex);
        }
    }
    
    /// <summary>
    /// Extracts the Redis server hostname from a connection string.
    /// Handles various connection string formats efficiently.
    /// </summary>
    /// <param name="connectionString">Redis connection string</param>
    /// <returns>Server hostname or "Unknown" if parsing fails</returns>
    static string ExtractRedisServerInfo(string connectionString)
    {
        try
        {
            // Connection string format: "hostname:port,password=...,ssl=True"
            // Extract just the hostname part before the first comma and colon
            var serverPart = connectionString.Split(',')[0];
            return serverPart.Split(':')[0];
        }
        catch
        {
            return "Unknown";
        }
    }

}


