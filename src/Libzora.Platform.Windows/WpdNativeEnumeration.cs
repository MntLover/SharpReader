using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Libzora.Core;

namespace Libzora.Platform.Windows;

[ComImport, Guid("10ECE955-CF41-4728-BFA0-41EEDF1BBF19"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumPortableDeviceObjectIDs
{
    [PreserveSig]
    int Next(uint cObjects, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] objectIds, out uint fetched);

    [PreserveSig]
    int Skip(uint cObjects);

    [PreserveSig]
    int Reset();

    [PreserveSig]
    int Clone([MarshalAs(UnmanagedType.Interface)] out IEnumPortableDeviceObjectIDs cloned);

    [PreserveSig]
    int Cancel();
}

[ComImport, Guid("7F6D695C-03DF-4439-A809-59266BEEE3A6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceProperties
{
    [PreserveSig]
    int GetSupportedProperties(
        [MarshalAs(UnmanagedType.LPWStr)] string objectId,
        [MarshalAs(UnmanagedType.Interface)] out IPortableDeviceKeyCollection keys);

    [PreserveSig]
    int GetPropertyAttributes(
        [MarshalAs(UnmanagedType.LPWStr)] string objectId,
        ref WpdNativeTransfer.PropertyKey key,
        [MarshalAs(UnmanagedType.Interface)] out WpdNativeTransfer.IPortableDeviceValues attributes);

    [PreserveSig]
    int GetValues(
        [MarshalAs(UnmanagedType.LPWStr)] string objectId,
        [MarshalAs(UnmanagedType.Interface)] IPortableDeviceKeyCollection keys,
        [MarshalAs(UnmanagedType.Interface)] out WpdNativeTransfer.IPortableDeviceValues values);

    [PreserveSig]
    int SetValues(
        [MarshalAs(UnmanagedType.LPWStr)] string objectId,
        [MarshalAs(UnmanagedType.Interface)] WpdNativeTransfer.IPortableDeviceValues values,
        [MarshalAs(UnmanagedType.Interface)] out WpdNativeTransfer.IPortableDeviceValues results);

    [PreserveSig]
    int Delete(
        [MarshalAs(UnmanagedType.LPWStr)] string objectId,
        [MarshalAs(UnmanagedType.Interface)] IPortableDeviceKeyCollection keys);

    [PreserveSig]
    int Cancel();
}

[ComImport, Guid("DADA2357-E0AD-492E-98DB-DD61C53BA353"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceKeyCollection
{
    [PreserveSig]
    int GetCount(out uint count);

    [PreserveSig]
    int GetAt(uint index, out WpdNativeTransfer.PropertyKey key);

    [PreserveSig]
    int Add(ref WpdNativeTransfer.PropertyKey key);

    [PreserveSig]
    int Clear();

    [PreserveSig]
    int RemoveAt(uint index);
}

internal sealed record WpdObjectInfo(
    string ObjectId,
    string FileName,
    bool IsFolder,
    long Size,
    DateTimeOffset? ModifiedAt);

internal sealed record WpdAnnotationDbInfo(
    string ObjectId,
    string RelativePath,
    long Size,
    DateTimeOffset? ModifiedAt);

/// <summary>
/// Reuses a single native IPortableDevice session for fast batch enumeration,
/// metadata/index transfers, thumbnail reads and annotation metadata discovery.
/// </summary>
internal sealed class WpdNativeSession : IDisposable
{
    private const string DeviceRootObjectId = "DEVICE";
    private const uint EnumerationBatchSize = 64;

    private static readonly Guid PortableDeviceKeyCollectionClassId = new("DE2D022D-2480-43BE-97F0-D1FA2CF98F4F");
    private static readonly Guid PropVariantCollectionClassId = new("08A99E2F-6D6D-4B80-AF5A-BAF2BCBE4CB9");

    private static readonly WpdNativeTransfer.PropertyKey WpdObjectContentType =
        new(WpdNativeTransfer.WpdObjectPropertySet, 7);
    private static readonly WpdNativeTransfer.PropertyKey WpdObjectDateModified =
        new(WpdNativeTransfer.WpdObjectPropertySet, 19);
    private static readonly WpdNativeTransfer.PropertyKey WpdFunctionalObjectCategory =
        new(new Guid("8F052D93-ABCA-4FC5-A5AC-B01DF4DBE598"), 2);

    private static readonly Guid WpdContentTypeFolder = new("27E2E392-A111-48E0-AB0C-E17705A05F85");
    private static readonly Guid WpdContentTypeFunctionalObject = new("99ED0160-17FF-4C44-9D98-1D7A6F941921");
    private static readonly Guid WpdFunctionalCategoryStorage = new("23F05BBC-15DE-4C2A-A55B-A9AF5CE412EF");

    private readonly WpdNativeTransfer.IPortableDevice _device;
    private readonly WpdNativeTransfer.IPortableDeviceValues _clientInfo;
    private readonly WpdNativeTransfer.IPortableDeviceContent _content;
    private readonly IPortableDeviceProperties _properties;
    private readonly WpdNativeTransfer.IPortableDeviceResources _resources;
    private readonly IPortableDeviceKeyCollection _propertyKeys;
    private readonly IPortableDeviceKeyCollection _storageKeys;

    private Dictionary<string, WpdObjectInfo>? _thumbnailCache;
    private bool _thumbnailFolderMissing;
    private bool _disposed;

    public WpdNativeSession(KindleDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var devicePath = WpdNativeTransfer.GetPortableDevicePath(device.RootPath);

        _device = WpdNativeTransfer.CreateComObject<WpdNativeTransfer.IPortableDevice>(
            WpdNativeTransfer.PortableDeviceClassId);
        _clientInfo = WpdNativeTransfer.CreateComObject<WpdNativeTransfer.IPortableDeviceValues>(
            WpdNativeTransfer.PortableDeviceValuesClassId);
        WpdNativeTransfer.ThrowIfFailed(_device.Open(devicePath, _clientInfo), "打开设备的原生 WPD 会话");

        WpdNativeTransfer.ThrowIfFailed(_device.Content(out _content), "获取设备的 WPD 内容接口");
        WpdNativeTransfer.ThrowIfFailed(_content.Properties(out _properties), "获取设备的 WPD 属性接口");
        WpdNativeTransfer.ThrowIfFailed(_content.Transfer(out _resources), "获取设备的 WPD 资源接口");

        _propertyKeys = WpdNativeTransfer.CreateComObject<IPortableDeviceKeyCollection>(PortableDeviceKeyCollectionClassId);
        AddKey(_propertyKeys, WpdObjectContentType);
        AddKey(_propertyKeys, WpdNativeTransfer.WpdObjectName);
        AddKey(_propertyKeys, WpdNativeTransfer.WpdObjectOriginalFileName);
        AddKey(_propertyKeys, WpdNativeTransfer.WpdObjectSize);
        AddKey(_propertyKeys, WpdObjectDateModified);

        _storageKeys = WpdNativeTransfer.CreateComObject<IPortableDeviceKeyCollection>(PortableDeviceKeyCollectionClassId);
        AddKey(_storageKeys, WpdObjectContentType);
        AddKey(_storageKeys, WpdFunctionalObjectCategory);
        AddKey(_storageKeys, WpdNativeTransfer.WpdObjectName);
        AddKey(_storageKeys, WpdNativeTransfer.WpdObjectOriginalFileName);

        StorageObjectId = ResolvePrimaryStorageObjectId();
    }

    public string StorageObjectId { get; }

    public IReadOnlyList<WpdObjectInfo> EnumerateChildren(string parentObjectId, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IEnumPortableDeviceObjectIDs? enumerator = null;
        var results = new List<WpdObjectInfo>();
        var idBuffer = new IntPtr[EnumerationBatchSize];
        try
        {
            WpdNativeTransfer.ThrowIfFailed(
                _content.EnumObjects(0, parentObjectId, IntPtr.Zero, out enumerator),
                "枚举设备目录对象");

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Array.Clear(idBuffer, 0, idBuffer.Length);
                var hr = enumerator.Next(EnumerationBatchSize, idBuffer, out var fetched);
                if (hr < 0)
                    WpdNativeTransfer.ThrowIfFailed(hr, "读取设备对象列表");
                if (fetched == 0) break;

                try
                {
                    for (var index = 0; index < fetched; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var objectId = Marshal.PtrToStringUni(idBuffer[index]);
                        if (string.IsNullOrWhiteSpace(objectId)) continue;
                        if (TryReadObjectInfo(objectId, out var info))
                            results.Add(info);
                    }
                }
                finally
                {
                    for (var index = 0; index < idBuffer.Length; index++)
                    {
                        if (idBuffer[index] != IntPtr.Zero)
                        {
                            Marshal.FreeCoTaskMem(idBuffer[index]);
                            idBuffer[index] = IntPtr.Zero;
                        }
                    }
                }

                if (fetched < EnumerationBatchSize && hr != 0) break;
            }
        }
        finally
        {
            WpdNativeTransfer.Release(enumerator);
        }

        return results;
    }

    public IReadOnlyList<KindleBook> ScanBooks(
        KindleDevice device,
        IReadOnlySet<string> supportedExtensions,
        CancellationToken cancellationToken,
        IDictionary<string, string>? objectIds = null,
        Action<KindleBook>? onBookFound = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var documentsObjectId = ResolveRelativeFolder(StorageObjectId, device.Profile.BooksDirectory, cancellationToken);
        if (documentsObjectId is null) return [];

        var books = new List<KindleBook>();
        var folders = new Stack<(string ObjectId, string RelativePath, int Depth)>();
        folders.Push((documentsObjectId, string.Empty, 0));

        while (folders.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = folders.Pop();
            var children = EnumerateChildren(entry.ObjectId, cancellationToken);
            foreach (var child in children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relativePath = string.IsNullOrEmpty(entry.RelativePath)
                    ? child.FileName
                    : $"{entry.RelativePath}\\{child.FileName}";
                if (child.IsFolder)
                {
                    if (!device.Profile.ShouldSkipBookDirectory(child.FileName, entry.Depth == 0))
                        folders.Push((child.ObjectId, relativePath, entry.Depth + 1));
                    continue;
                }

                var extension = Path.GetExtension(child.FileName);
                if (!supportedExtensions.Contains(extension) || !device.Profile.IsBookPath(relativePath))
                    continue;

                var book = new KindleBook
                {
                    RelativePath = relativePath,
                    Format = extension.TrimStart('.').ToLowerInvariant(),
                    Size = child.Size,
                    ModifiedAt = child.ModifiedAt,
                    Sha256 = string.Empty,
                    IsManagedByLibzora = false
                };
                books.Add(book);
                if (objectIds is not null)
                    objectIds[relativePath] = child.ObjectId;
                onBookFound?.Invoke(book);
            }
        }

        return books.OrderBy(book => book.RelativePath, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public void CopyObjectToLocal(
        string objectId,
        string destinationPath,
        long expectedSize,
        CancellationToken cancellationToken,
        bool overwrite = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(objectId))
            throw new IOException("设备源文件的 WPD 对象 ID 为空。");

        var temporaryPath = $"{destinationPath}.{Guid.NewGuid():N}.libzora-part";
        IStream? source = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            uint optimalReadBufferSize = 0;
            var resourceKey = WpdNativeTransfer.WpdResourceDefault;
            WpdNativeTransfer.ThrowIfFailed(
                _resources.GetStream(
                    objectId,
                    ref resourceKey,
                    WpdNativeTransfer.StgmRead,
                    ref optimalReadBufferSize,
                    out source),
                "打开设备资源读取流");
            if (source is null)
                throw new IOException("设备未返回资源读取流。");

            WpdNativeTransfer.CopyFromDevice(
                source,
                temporaryPath,
                expectedSize,
                optimalReadBufferSize,
                cancellationToken);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
            File.Move(temporaryPath, destinationPath, overwrite);
        }
        finally
        {
            WpdNativeTransfer.Release(source);
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public bool TryCopyThumbnailToLocal(
        string thumbnailFileName,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(thumbnailFileName) || thumbnailFileName.IndexOfAny(['\\', '/']) >= 0)
            return false;

        if (!EnsureThumbnailCache(cancellationToken) || _thumbnailCache is null)
            return false;
        if (!_thumbnailCache.TryGetValue(thumbnailFileName, out var entry) || entry.IsFolder)
            return false;

        CopyObjectToLocal(entry.ObjectId, destinationPath, entry.Size, cancellationToken, overwrite: true);
        return File.Exists(destinationPath);
    }

    public string? TryReadRootFileText(
        string fileName,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(['\\', '/']) >= 0)
            return null;

        var stagingDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "wpd-index-read", Guid.NewGuid().ToString("N"));
        try
        {
            var children = EnumerateChildren(StorageObjectId, cancellationToken);
            var target = children.FirstOrDefault(child =>
                !child.IsFolder && string.Equals(child.FileName, fileName, StringComparison.OrdinalIgnoreCase));
            if (target is null || target.Size <= 0 || target.Size > maxBytes)
                return null;

            Directory.CreateDirectory(stagingDirectory);
            var localPath = Path.Combine(stagingDirectory, fileName);
            CopyObjectToLocal(target.ObjectId, localPath, target.Size, cancellationToken, overwrite: true);
            return File.ReadAllText(localPath, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is COMException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try { if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public void TryWriteRootFileText(
        string fileName,
        string content,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(['\\', '/']) >= 0)
            return;

        var stagingDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "wpd-index-write", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(stagingDirectory);
            var localPath = Path.Combine(stagingDirectory, fileName);
            File.WriteAllText(localPath, content, new UTF8Encoding(false));

            var children = EnumerateChildren(StorageObjectId, cancellationToken);
            var existing = children.FirstOrDefault(child =>
                !child.IsFolder && string.Equals(child.FileName, fileName, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                DeleteObjectById(existing.ObjectId);
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var remaining = EnumerateChildren(StorageObjectId, cancellationToken).Any(child =>
                        !child.IsFolder && string.Equals(child.FileName, fileName, StringComparison.OrdinalIgnoreCase));
                    if (!remaining) break;
                    Thread.Sleep(150);
                }
            }

            UploadFileToParent(StorageObjectId, localPath, fileName, cancellationToken);
        }
        catch (Exception exception) when (exception is COMException or IOException or UnauthorizedAccessException)
        {
            // Device-root index writes are best-effort and must never fail a scan.
        }
        finally
        {
            try { if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public (IReadOnlyList<WpdAnnotationDbInfo> Databases, IReadOnlyList<string> SdrFolders) FindAnnotationMetadata(
        KindleDevice device,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        const string databaseName = "ksdk_annotation_v1.db";
        var databases = new List<WpdAnnotationDbInfo>();
        var sdrFolders = new List<string>();

        var annotationRootId = ResolveRelativeFolder(StorageObjectId, @"system\ksdk\.annotations", cancellationToken);
        if (annotationRootId is not null)
        {
            var folders = new Stack<(string ObjectId, string RelativePath, int Depth)>();
            folders.Push((annotationRootId, @"system\ksdk\.annotations", 0));
            while (folders.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = folders.Pop();
                foreach (var child in EnumerateChildren(entry.ObjectId, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relativePath = $"{entry.RelativePath}\\{child.FileName}";
                    if (child.IsFolder)
                    {
                        if (entry.Depth < 4)
                            folders.Push((child.ObjectId, relativePath, entry.Depth + 1));
                        continue;
                    }
                    if (child.FileName.Equals(databaseName, StringComparison.OrdinalIgnoreCase))
                    {
                        databases.Add(new WpdAnnotationDbInfo(
                            child.ObjectId,
                            relativePath,
                            child.Size,
                            child.ModifiedAt));
                    }
                }
            }
        }

        var documentsObjectId = ResolveRelativeFolder(StorageObjectId, device.Profile.BooksDirectory, cancellationToken);
        if (documentsObjectId is not null)
        {
            foreach (var child in EnumerateChildren(documentsObjectId, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (child.IsFolder && child.FileName.EndsWith(".sdr", StringComparison.OrdinalIgnoreCase))
                    sdrFolders.Add(child.FileName);
            }
        }

        var accountDatabases = databases
            .Where(item => item.RelativePath.Split('\\', '/').Any(segment =>
                segment.StartsWith("amzn1.account.", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        return (
            accountDatabases.Length > 0 ? accountDatabases : databases.ToArray(),
            sdrFolders);
    }

    private bool EnsureThumbnailCache(CancellationToken cancellationToken)
    {
        if (_thumbnailCache is not null) return true;
        if (_thumbnailFolderMissing) return false;

        var folderId = ResolveRelativeFolder(StorageObjectId, @"system\thumbnails", cancellationToken);
        if (folderId is null)
        {
            _thumbnailFolderMissing = true;
            return false;
        }

        var map = new Dictionary<string, WpdObjectInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in EnumerateChildren(folderId, cancellationToken))
        {
            if (!child.IsFolder && !string.IsNullOrWhiteSpace(child.FileName))
                map[child.FileName] = child;
        }
        _thumbnailCache = map;
        return true;
    }

    private string? ResolveRelativeFolder(string rootObjectId, string? relativePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return rootObjectId;
        var currentId = rootObjectId;
        foreach (var segment in relativePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var match = EnumerateChildren(currentId, cancellationToken)
                .FirstOrDefault(child => child.IsFolder && string.Equals(child.FileName, segment, StringComparison.OrdinalIgnoreCase));
            if (match is null) return null;
            currentId = match.ObjectId;
        }
        return currentId;
    }

    private string ResolvePrimaryStorageObjectId()
    {
        IEnumPortableDeviceObjectIDs? enumerator = null;
        var idBuffer = new IntPtr[16];
        string? fallbackId = null;
        try
        {
            WpdNativeTransfer.ThrowIfFailed(
                _content.EnumObjects(0, DeviceRootObjectId, IntPtr.Zero, out enumerator),
                "枚举设备存储根对象");

            while (true)
            {
                Array.Clear(idBuffer, 0, idBuffer.Length);
                var hr = enumerator.Next(16, idBuffer, out var fetched);
                if (hr < 0)
                    WpdNativeTransfer.ThrowIfFailed(hr, "读取设备存储根对象");
                if (fetched == 0) break;

                try
                {
                    for (var index = 0; index < fetched; index++)
                    {
                        var candidateId = Marshal.PtrToStringUni(idBuffer[index]);
                        if (string.IsNullOrWhiteSpace(candidateId)) continue;
                        fallbackId ??= candidateId;
                        if (IsStorageObject(candidateId))
                            return candidateId;
                    }
                }
                finally
                {
                    for (var index = 0; index < idBuffer.Length; index++)
                    {
                        if (idBuffer[index] != IntPtr.Zero)
                        {
                            Marshal.FreeCoTaskMem(idBuffer[index]);
                            idBuffer[index] = IntPtr.Zero;
                        }
                    }
                }

                if (fetched < 16 && hr != 0) break;
            }
        }
        finally
        {
            WpdNativeTransfer.Release(enumerator);
        }

        return fallbackId ?? throw new IOException("无法读取设备内部存储。");
    }

    private bool IsStorageObject(string objectId)
    {
        WpdNativeTransfer.IPortableDeviceValues? values = null;
        try
        {
            var hr = _properties.GetValues(objectId, _storageKeys, out values);
            if (hr < 0 || values is null) return false;
            var contentTypeKey = WpdObjectContentType;
            if (values.GetGuidValue(ref contentTypeKey, out var contentType) >= 0
                && contentType == WpdContentTypeFunctionalObject)
            {
                var categoryKey = WpdFunctionalObjectCategory;
                if (values.GetGuidValue(ref categoryKey, out var category) >= 0
                    && category == WpdFunctionalCategoryStorage)
                    return true;
            }
            return contentType == WpdContentTypeFolder;
        }
        finally
        {
            WpdNativeTransfer.Release(values);
        }
    }

    private bool TryReadObjectInfo(string objectId, out WpdObjectInfo info)
    {
        WpdNativeTransfer.IPortableDeviceValues? values = null;
        try
        {
            var hr = _properties.GetValues(objectId, _propertyKeys, out values);
            if (hr < 0)
                WpdNativeTransfer.ThrowIfFailed(hr, "读取设备对象属性");
            if (values is null)
            {
                info = null!;
                return false;
            }

            var contentTypeKey = WpdObjectContentType;
            var isFolder = values.GetGuidValue(ref contentTypeKey, out var contentType) >= 0
                && contentType == WpdContentTypeFolder;

            var fileName = TryGetString(values, WpdNativeTransfer.WpdObjectOriginalFileName);
            if (string.IsNullOrWhiteSpace(fileName))
                fileName = TryGetString(values, WpdNativeTransfer.WpdObjectName);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                info = null!;
                return false;
            }

            long size = 0;
            if (!isFolder)
            {
                var sizeKey = WpdNativeTransfer.WpdObjectSize;
                if (values.GetUnsignedLargeIntegerValue(ref sizeKey, out var rawSize) >= 0)
                    size = rawSize <= long.MaxValue ? (long)rawSize : long.MaxValue;
            }

            var modifiedAt = isFolder ? null : TryGetDateTimeOffset(values, WpdObjectDateModified);
            info = new WpdObjectInfo(objectId, fileName, isFolder, size, modifiedAt);
            return true;
        }
        finally
        {
            WpdNativeTransfer.Release(values);
        }
    }

    private void DeleteObjectById(string objectId)
    {
        WpdNativeTransfer.IPortableDevicePropVariantCollection? ids = null;
        WpdNativeTransfer.IPortableDevicePropVariantCollection? results = null;
        var value = Marshal.AllocCoTaskMem(24);
        var text = Marshal.StringToCoTaskMemUni(objectId);
        try
        {
            for (var i = 0; i < 24; i++) Marshal.WriteByte(value, i, 0);
            Marshal.WriteInt16(value, 31); // VT_LPWSTR
            Marshal.WriteIntPtr(value, 8, text);
            ids = WpdNativeTransfer.CreateComObject<WpdNativeTransfer.IPortableDevicePropVariantCollection>(
                PropVariantCollectionClassId);
            WpdNativeTransfer.ThrowIfFailed(ids.Add(value), "添加待删除设备对象");
            WpdNativeTransfer.ThrowIfFailed(_content.Delete(0, ids, out results), "删除设备索引对象");
            if (results is not null)
            {
                for (var i = 0; i < 24; i++) Marshal.WriteByte(value, i, 0);
                WpdNativeTransfer.ThrowIfFailed(results.GetAt(0, value), "读取设备索引删除结果");
                if (Marshal.ReadInt16(value) == 10)
                    WpdNativeTransfer.ThrowIfFailed(Marshal.ReadInt32(value, 8), "删除设备索引对象");
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
            Marshal.FreeCoTaskMem(value);
            WpdNativeTransfer.Release(results);
            WpdNativeTransfer.Release(ids);
        }
    }

    private void UploadFileToParent(
        string parentObjectId,
        string sourcePath,
        string fileName,
        CancellationToken cancellationToken)
    {
        var sourceInfo = new FileInfo(sourcePath);
        WpdNativeTransfer.IPortableDeviceValues? properties = null;
        IStream? destination = null;
        try
        {
            properties = WpdNativeTransfer.CreateComObject<WpdNativeTransfer.IPortableDeviceValues>(
                WpdNativeTransfer.PortableDeviceValuesClassId);
            WpdNativeTransfer.SetStringValue(properties, WpdNativeTransfer.WpdObjectParentId, parentObjectId, "目标目录");
            WpdNativeTransfer.SetUnsignedLargeIntegerValue(
                properties, WpdNativeTransfer.WpdObjectSize, checked((ulong)sourceInfo.Length), "文件大小");
            WpdNativeTransfer.SetStringValue(properties, WpdNativeTransfer.WpdObjectOriginalFileName, fileName, "原始文件名");
            WpdNativeTransfer.SetStringValue(properties, WpdNativeTransfer.WpdObjectName, fileName, "文件名");

            uint optimalWriteBufferSize = 0;
            WpdNativeTransfer.ThrowIfFailed(
                _content.CreateObjectWithPropertiesAndData(
                    properties,
                    out destination,
                    ref optimalWriteBufferSize,
                    IntPtr.Zero),
                "创建设备索引文件");
            if (destination is null)
                throw new IOException("设备未返回文件写入数据流。");

            WpdNativeTransfer.CopyToDevice(
                sourcePath,
                sourceInfo.Length,
                destination,
                optimalWriteBufferSize,
                progress: null,
                fileName,
                cancellationToken);
        }
        catch
        {
            if (destination is not null)
            {
                try { destination.Revert(); }
                catch { }
            }
            throw;
        }
        finally
        {
            WpdNativeTransfer.Release(destination);
            WpdNativeTransfer.Release(properties);
        }
    }

    private static string? TryGetString(
        WpdNativeTransfer.IPortableDeviceValues values,
        WpdNativeTransfer.PropertyKey key)
    {
        if (values.GetStringValue(ref key, out var pointer) < 0 || pointer == IntPtr.Zero)
            return null;
        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    private static DateTimeOffset? TryGetDateTimeOffset(
        WpdNativeTransfer.IPortableDeviceValues values,
        WpdNativeTransfer.PropertyKey key)
    {
        var propVariant = Marshal.AllocCoTaskMem(24);
        try
        {
            for (var i = 0; i < 24; i++) Marshal.WriteByte(propVariant, i, 0);
            if (values.GetValue(ref key, propVariant) < 0) return null;
            var vt = (ushort)Marshal.ReadInt16(propVariant, 0);
            switch (vt)
            {
                case 7: // VT_DATE
                {
                    var oaDate = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(propVariant, 8));
                    return ConvertWpdAutomationDate(oaDate, TimeZoneInfo.Local);
                }
                case 64: // VT_FILETIME
                {
                    var fileTime = Marshal.ReadInt64(propVariant, 8);
                    return fileTime > 0 ? new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime)) : null;
                }
                case 31: // VT_LPWSTR
                {
                    var text = Marshal.PtrToStringUni(Marshal.ReadIntPtr(propVariant, 8));
                    return DateTimeOffset.TryParse(text, out var parsed)
                        ? parsed.ToUniversalTime()
                        : null;
                }
                default:
                    return null;
            }
        }
        catch (ArgumentException)
        {
            return null;
        }
        finally
        {
            _ = PropVariantClear(propVariant);
            Marshal.FreeCoTaskMem(propVariant);
        }
    }

    // Shell's WPD System.DateModified projection converts VT_DATE once before
    // exposing an unspecified DateTime. Match that projection so native and
    // fallback scans share timestamps, cache keys and the displayed date.
    internal static DateTimeOffset ConvertWpdAutomationDate(double oaDate, TimeZoneInfo localTimeZone)
    {
        var deviceDate = DateTime.FromOADate(oaDate);
        var shellWallTime = DateTime.SpecifyKind(
            TimeZoneInfo.ConvertTimeToUtc(deviceDate, localTimeZone), DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(shellWallTime, localTimeZone));
    }

    private static void AddKey(IPortableDeviceKeyCollection collection, WpdNativeTransfer.PropertyKey key) =>
        WpdNativeTransfer.ThrowIfFailed(collection.Add(ref key), "添加 WPD 属性键");

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(IntPtr propVariant);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        WpdNativeTransfer.Release(_storageKeys);
        WpdNativeTransfer.Release(_propertyKeys);
        WpdNativeTransfer.Release(_resources);
        WpdNativeTransfer.Release(_properties);
        WpdNativeTransfer.Release(_content);
        WpdNativeTransfer.Release(_device);
        WpdNativeTransfer.Release(_clientInfo);
    }
}
