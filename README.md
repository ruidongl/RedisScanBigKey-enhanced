# RedisScanBigKey - Enhanced Edition with Managed Identity Support
C# code sample to efficiently scan through an Azure Redis cache and output big keys using .NET 8.0 with modern Azure AD authentication.

## Features

### 🚀 Latest Update: Azure AD Managed Identity Support!
- ✅ **Managed Identity Authentication**: Modern Azure AD authentication for secure access
- ✅ **Connection String Fallback**: Backward compatibility with traditional authentication
- ✅ **Enhanced Security**: No need to store Redis access keys in connection strings
- ✅ **Production Ready**: Follows Azure security best practices

### 🎯 Performance & Efficiency
- **Uses `MEMORY USAGE` command** - Efficient memory footprint calculation without fetching values
- **Supports all Redis data types** - String, Hash, List, Set, SortedSet with accurate sizing
- **Semaphore throttling** - Prevents Redis server overload with configurable concurrency
- **Progress reporting** - Real-time scan progress with detailed statistics

### 🛡️ Authentication Methods

#### Managed Identity (Recommended)
```bash
# Configure your Azure AD Object ID in the code first
RedisScanBigKey.exe "myredis.redis.cache.windows.net"
RedisScanBigKey.exe "myredis.redis.cache.windows.net" "managedidentity" 204800 2000
```

#### Connection String (Legacy)
```bash
RedisScanBigKey.exe "myredis.redis.cache.windows.net:6380,password=xxx,ssl=True" "key"
RedisScanBigKey.exe "myredis.redis.cache.windows.net:6380,password=xxx,ssl=True" "key" 102400 1000
```

## Configuration for Managed Identity

Before using managed identity authentication:

1. **Get your Azure AD Object ID**:
   ```powershell
   (Get-AzADUser -UserPrincipalName "your-email@domain.com").Id
   ```

2. **Update the code** with your Azure AD Object ID:
   - Replace `"YOUR_AZURE_AD_OBJECT_ID_HERE"` in Program.cs
   - Replace `"youruser@yourdomain.com"` with your UPN

3. **Configure Redis Cache access policies**:
   - Azure Portal → Redis Cache → Access control → Access policies
   - Add your Azure AD user with "Data Owner" or "Data Contributor" role

## Usage Examples

### Quick Scan with Default Settings
```bash
# Uses managed identity, 100KB threshold, 1000 keys per batch
RedisScanBigKey.exe "myredis.redis.cache.windows.net"
```

### Custom Threshold and Batch Size
```bash
# 200KB threshold, 2000 keys per batch
RedisScanBigKey.exe "myredis.redis.cache.windows.net" "managedidentity" 204800 2000
```

### Legacy Connection String
```bash
# Traditional password authentication
RedisScanBigKey.exe "myredis.redis.cache.windows.net:6380,password=xxx,ssl=True" "key"
```

## Sample Output

```
🔗 Step 1: Connecting to Redis...
   Using Managed Identity authentication
   Redis server: myredis.redis.cache.windows.net
   Getting access token from Managed Identity...
   Access token obtained (expires: 2025-10-22 01:30:15)
   Connecting with Azure AD Object ID...
   ✅ Successfully connected with Azure AD authentication
   Redis connection established with Managed Identity
✅ Connected to Redis successfully!

📊 Step 2: Starting big key scan...
   Big key threshold: 50,000 bytes (48.8 KB)
   Scan batch size: 500 keys

Big Key 1: cache:407:ENlGzoBM, Type: String, Memory Usage: 1,048,640 bytes, Key Name Length: 18
Big Key 2: session:1841:yzWmukfw, Type: Hash, Memory Usage: 1,230,296 bytes, Key Name Length: 21
📈 Scanned 501 keys, found 20 big keys (cursor: 4092)
...

🎉 Scan completed!
📊 Total number of keys above the threshold of 50,000 bytes: 100
📊 Total number of keys in the cache: 2,050
📊 Big key percentage: 4.88%
```

## Technical Improvements

### ✅ Authentication Enhancements
- **Azure DefaultAzureCredential**: Supports multiple authentication methods
- **Optimized token handling**: Efficient token acquisition and refresh
- **Fallback mechanisms**: Multiple authentication strategies for reliability

### ✅ Performance Optimizations
- **MEMORY USAGE command**: More accurate than value-based size estimation
- **Type-specific fallbacks**: Handles Redis versions without MEMORY USAGE
- **Concurrent processing**: Semaphore-controlled parallel key analysis
- **Efficient progress tracking**: Real-time statistics without performance impact

### ✅ User Experience
- **Enhanced error messages**: Detailed troubleshooting information
- **Progress indicators**: Visual feedback during long-running scans
- **Comprehensive statistics**: Key counts, percentages, and memory usage
- **Professional output formatting**: Clear, readable results

## Build and Run

```bash
cd RedisScanBigKey-master/RedisScanBigKey
dotnet build
dotnet run -- "myredis.redis.cache.windows.net"
```

## Requirements

- .NET 8.0 SDK
- StackExchange.Redis 2.6.122+
- Azure.Identity 1.12.1+
- Azure Redis Cache or compatible Redis instance

## Security Benefits

- ✅ **No stored passwords**: Managed identity eliminates connection string secrets
- ✅ **Azure AD integration**: Centralized identity and access management
- ✅ **Role-based access**: Fine-grained permissions through Azure RBAC
- ✅ **Token rotation**: Automatic credential refresh and expiration handling

This enhanced implementation provides a modern, secure, and efficient solution for identifying large keys in Redis caches with enterprise-grade authentication.
