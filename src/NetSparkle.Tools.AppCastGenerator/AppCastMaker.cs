using Microsoft.Extensions.Logging;
using NetSparkleUpdater.AppCastHandlers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace NetSparkleUpdater.AppCastGenerator
{
    public abstract class AppCastMaker
    {
        private static readonly string[] _operatingSystems = ["windows", "mac", "linux"];

        protected readonly ILogger _logger;
        private readonly SignatureManager _signatureManager;
        protected Options _opts;

        public AppCastMaker(ILogger logger, SignatureManager signatureManager, Options options)
        {
            _logger = logger;
            _signatureManager = signatureManager;
            _opts = options;
        }

        // to create your own app cast maker, you need to override the following three functions

        /// <summary>
        /// Get the file extension (without any "." preceding the extension) for the app cast file.
        /// e.g., "xml"
        /// </summary>
        /// <returns>Extension for the app cast file</returns>
        public abstract string GetAppCastExtension();
        /// <summary>
        /// Serialize a list of AppCastItem items to a file at the given path with the given title.
        /// Overwrites any file at the given path. Does not verify that the given directory structure
        /// for the output file exists.
        /// </summary>
        /// <param name="items">List of AppCastItem items to write</param>
        /// <param name="applicationTitle">Title of application (or app cast)</param>
        /// <param name="stream">Output stream</param>
        public abstract void SerializeItems(List<AppCastItem> items, string applicationTitle, Stream stream);
        /// <summary>
        /// Loads an existing app cast file and loads its AppCastItem items and any product name that is in the file.
        /// Should not return duplicate versions.
        /// Sorting should be done after reading in the file is done and items are parsed, as duplicates
        /// will be overwritten in the order they are read.
        /// The items list should always be non-null and sorted by AppCastItem.Version descending when the function
        /// is complete.
        /// </summary>
        /// <param name="stream">Stream for app cast file to read</param>
        /// <param name="overwriteOldItemsInAppcast">If true and an item is loaded with a version that has already been found,
        /// overwrite the already found item with the newly found one</param>
        /// <returns>Tuple of items and the product name (product name can be null if file does not exist or file 
        /// does not contain a product name)</returns>
        public abstract (List<AppCastItem> Items, string? ProductName) GetItemsAndProductNameFromExistingAppCast(Stream stream, bool overwriteOldItemsInAppcast);

        // Function to check if a segment is a valid version
        private static bool ContainsValidVersionInfo(string segment)
        {
            // regex from: https://github.com/semver/semver/issues/232
            // Regex for simple version numbers (X.X.X or X.X.X.X)
            string simpleVersionPattern = @"^\d+(\.\d+){1,3}$";
            // Regex for semantic versioning
            string semverPattern = @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)"
                                + @"(-((0|[1-9]\d*)|\d*[a-zA-Z-][0-9a-zA-Z-]*)"
                                + @"(\.(0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*))*)?"
                                + @"(\+[0-9a-zA-Z-]+(\.[0-9a-zA-Z-]+)*)?$";
            return Regex.IsMatch(segment, simpleVersionPattern) || Regex.IsMatch(segment, semverPattern);
        }

        // This regex finds the first text block that is not preceded by a + or - 
        // and is followed by a number (starting from left)
        private static string RemoveTextBlockFromLeft(string input)
        {
            if (!Regex.IsMatch(input, @"\d"))
            {
                return string.Empty;
            }

            if (Regex.IsMatch(input, @"[+-]"))
            {
                var match = Regex.Match(input, @"(?<![+-])[a-zA-Z]+(?=\d)");
                if (match.Success)
                {
                    return input[..match.Index];
                }
                return input;
            }
            else
            {
                var match = Regex.Match(input, @"[a-zA-Z]");
                if (match.Success)
                {
                    return input[..match.Index];
                }
                return input;
            }
        }

        // This regex finds the first text block that is not preceded 
        // by a + or - and is followed by a number (starting from right)
        // TODO: this func and RemoveTextBlockFromLeft need renaming and
        // clarifying; docs are not too great here and may be swapping left/right
        private static string RemoveTextBlockFromRight(string input)
        {
            var match = Regex.Match(input, @"(?<![a-zA-Z+-])[a-zA-Z]+(?=\d)");
            if (match.Success)
            {
                return input[(match.Index + match.Length)..];
            }
            return input;
        }

        private static string? SplitOnPeriodsAndFindVersion(string part)
        {
            // Start splitting and go from right to left.
            // Keep record of last applicable version and check one more segment before it.
            // If a check fails, then whatever we found previously is what we want.
            // Console.WriteLine("Splitting {0} on periods", part);
            var segments = part.Split('.');
            string tempSegment = string.Empty;
            bool lastVersionToCheck = false;
            string? lastValidVersionLeft = null;
            for (int i = segments.Length - 1; i >= 0; i--)
            {
                var segment = segments[i];
                // if segment has text in it, get rid of text and +/- symbol and just look at the number
                if (Regex.IsMatch(segment, @"[a-zA-Z]") && Regex.IsMatch(segment, @"\d"))
                {
                    // if the first char is a digit, the text is probably at the end.
                    // but we only want to apply this if we are looking at things like
                    // "1.0.0-beta1", not "1.0.0-beta.alpha", the latter of which is invalid,
                    // so we only apply this first check for the final segment
                    if (char.IsDigit(segment[0]) && i == segments.Length - 1)
                    {
                        segment = RemoveTextBlockFromRight(segment);
                    }
                    else
                    {
                        // only remove text if it's at start, e.g. "MyApp3.0.0"
                        var match = Regex.Matches(segment, @"[^+-]*[a-zA-Z][+-]?");
                        if (match.Count > 0)
                        {
                            segment = segment[(match.Last().Index + match.Last().Length)..];
                            lastVersionToCheck = true;
                        }
                    }
                }

                // add in what we just found to the overall version string and make sure it's still
                // a valid version string overall
                tempSegment = string.IsNullOrWhiteSpace(tempSegment) ? segment : segment + "." + tempSegment;
                tempSegment = tempSegment.Trim('.');
                if (ContainsValidVersionInfo(tempSegment))
                {
                    lastValidVersionLeft = tempSegment;
                }

                if (lastVersionToCheck)
                {
                    break;
                }
            }
            //Console.WriteLine("Returning {0}", lastValidVersionLeft);
            return lastValidVersionLeft;
        }

        private static string? FindVersionInfoInString(string str, bool removeTextFromLeft)
        {
            string? lastValidVersion = null;
            if (!string.IsNullOrWhiteSpace(str))
            {
                str = removeTextFromLeft ? RemoveTextBlockFromLeft(str) : RemoveTextBlockFromRight(str);
                // Make sure part has a number
                if (Regex.IsMatch(str, @"\d"))
                {
                    // Check if it has only numeric values and a simple version for quick check
                    if (Regex.IsMatch(str, @"^[\d.]+$") && ContainsValidVersionInfo(str))
                    {
                        lastValidVersion = str;
                    }
                    else
                    {
                        // It's more complex so we check if its semantic version before splitting
                        if (ContainsValidVersionInfo(str))
                        {
                            lastValidVersion = str;
                        }
                        else
                        {
                            var foundVersion = SplitOnPeriodsAndFindVersion(str);
                            if (foundVersion != null)
                            {
                                lastValidVersion = foundVersion;
                            }
                        }
                    }
                }
            }
            return lastValidVersion;
        }

        public static string? GetVersionFromName(string fullFileNameWithPath, string binaryDirectory = "", IEnumerable<string>? extensions = null)
        {
            // File name is empty
            if (string.IsNullOrWhiteSpace(fullFileNameWithPath))
            {
                return null;
            }

            // Filename has no extension or ends in .
            if (fullFileNameWithPath.EndsWith('.'))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(binaryDirectory))
            {
                fullFileNameWithPath = fullFileNameWithPath.Replace(binaryDirectory, string.Empty).Trim();
            }

            // Handle a sampling of complex extensions and remove them if they exist
            List<string> extensionPatterns = [@"\.tar\.gz$", @"\.tar$", @"\.gz$", @"\.zip$", @"\.txt$",
            @"\.exe$", @"\.bin$", @"\.msi$", @"\.excel", @"\.mcdx", @"\.pdf", @"\.dll", @"\.ted", @"\.dmg"];
            // handle user-defined extensions
            if (extensions != null)
            {
                foreach (var extension in extensions)
                {
                    var extPattern = extension;
                    if (!extension.StartsWith('.'))
                    {
                        extPattern = "." + extension;
                    }
                    extPattern = extPattern.Replace(".", @"\.");
                    extensionPatterns.Add(extPattern + "$");
                }
            }
            foreach (var pattern in extensionPatterns)
            {
                if (Regex.IsMatch(fullFileNameWithPath, pattern))
                {
                    fullFileNameWithPath = Regex.Replace(fullFileNameWithPath, pattern, string.Empty).Trim();
                    break;
                }
            }

            // Replace multiple spaces with a single space
            fullFileNameWithPath = Regex.Replace(fullFileNameWithPath, @"\s+", " ");

            // Replace _ with space
            fullFileNameWithPath = fullFileNameWithPath.Replace("_", " ");

            var folderSplit = fullFileNameWithPath.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

            // Loop through the last 4 folder names to find the version
            for (int j = folderSplit.Length - 1; j >= Math.Max(0, folderSplit.Length - 4); j--)
            {
                var fileName = folderSplit[j];

                // Split the filename by space to find the version segment
                var parts = fileName.Split(' ');

                // If there are multiple parts, we check the first and last parts only assuming version is in either
                // If the strings in the start and end both produce valid versions, we return the version from the end
                // If single string no spaces, we take the entire string and check it from left and right
                string leftPart = parts[0];
                string rightPart = parts.Length > 1 ? parts[^1] : parts[0];

                string? lastValidVersionLeft = FindVersionInfoInString(leftPart, removeTextFromLeft: true);
                string? lastValidVersionRight = FindVersionInfoInString(rightPart, removeTextFromLeft: false);
                // Right part is preferred over left part
                if (lastValidVersionRight != null)
                {
                    return lastValidVersionRight;
                }
                else if (lastValidVersionLeft != null)
                {
                    return lastValidVersionLeft;
                }
            }
            return null;
        }
        
        public static string? GetVersionFromAssembly(string fullFileNameWithPath)
        {
            return FileVersionInfo.GetVersionInfo(fullFileNameWithPath).ProductVersion?.Trim();
        }

        public static IEnumerable<string> GetExtensionsFromString(string extensions)
        {
            return extensions.Split(",").ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct();
        }

        public static IEnumerable<string> GetSearchExtensionsFromString(string extensions)
        {
            return GetExtensionsFromString(extensions)
                .Select(extension => $"*.{extension.Trim()}");
        }

        public static IEnumerable<string> FindBinaries(string binaryDirectory, IEnumerable<string> extensionsStringForSearch, bool searchSubdirectories)
        {
            if (binaryDirectory == ".")
            {
                binaryDirectory = Environment.CurrentDirectory;
            }
            var searchOption = searchSubdirectories ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            return extensionsStringForSearch.SelectMany(search => Directory.GetFiles(binaryDirectory, search, searchOption));
        }

        public string? GetVersionForBinary(FileInfo binaryFileInfo, bool useFileNameForVersion, string binaryDirectory, IEnumerable<string>? extensions = null)
        {
            if (binaryDirectory == ".")
            {
                binaryDirectory = Environment.CurrentDirectory;
            }
            string? productVersion = useFileNameForVersion
                ? GetVersionFromName(binaryFileInfo.FullName, Path.GetFullPath(binaryDirectory), extensions)
                : GetVersionFromAssembly(binaryFileInfo.FullName);
            if (productVersion == null)
            {
                if (useFileNameForVersion)
                {
                    _logger.LogError("Unable to determine version of binary {FilePath}; please make sure you have at least Major.Minor as a version number and not just one single digit", binaryFileInfo.Name);
                }
                else
                {
                    _logger.LogError("Unable to determine version of binary {FilePath}; try --file-extract-version parameter to determine version from file name", binaryFileInfo.Name);
                }
            }
            return productVersion;
        }

        public AppCastItem CreateAppCastItemFromFile(FileInfo binaryFileInfo, string? productName, SemVerLike productVersion, bool useChangelogs, string? changelogFileNamePrefix, string? channel)
        {
            var fullProductVersionString = productVersion.ToString();
            var itemTitle = string.IsNullOrWhiteSpace(productName)
                ? fullProductVersionString
                : productName + " " + fullProductVersionString;

            var urlEncodedFileName = Uri.EscapeDataString(binaryFileInfo.Name);
            var urlToUse = !string.IsNullOrWhiteSpace(_opts.BaseUrl)
                ? (_opts.BaseUrl.EndsWith('/') ? _opts.BaseUrl : _opts.BaseUrl + "/")
                : string.Empty;

            if (_opts.PrefixVersion)
            {
                urlToUse += $"{fullProductVersionString}/";
            }

            if (urlEncodedFileName.StartsWith('/') && urlEncodedFileName.Length > 1)
            {
                urlEncodedFileName = urlEncodedFileName[1..];
            }

            var remoteUpdateFile = $"{urlToUse}{urlEncodedFileName}";

            // changelog stuff
            var hasChangelogForFile = false;
            var changelogPath = ".";
            var changelogFileName = string.Empty;

            if (_opts.ChangeLogPath != null && !string.IsNullOrWhiteSpace(_opts.ChangeLogPath))
            {
                changelogFileName = fullProductVersionString + ".md";
                changelogPath = useChangelogs ? Path.Combine(_opts.ChangeLogPath, changelogFileName) : string.Empty;
                hasChangelogForFile = useChangelogs && File.Exists(changelogPath);
                if (useChangelogs && !hasChangelogForFile && !string.IsNullOrWhiteSpace(changelogFileNamePrefix))
                {
                    changelogPath = Path.Combine(_opts.ChangeLogPath, changelogFileNamePrefix.Trim() + " " + changelogFileName);
                    hasChangelogForFile = File.Exists(changelogPath);
                    if (!hasChangelogForFile)
                    {
                        // make one more effort if user doesn't want the space in there
                        changelogPath = Path.Combine(_opts.ChangeLogPath, changelogFileNamePrefix.Trim() + changelogFileName);
                        hasChangelogForFile = File.Exists(changelogPath);
                    }
                }
                // make an additional effort to find the changelog file if they didn't use the file name prefix and used their app's name instead.
                if (useChangelogs && !hasChangelogForFile)
                {
                    changelogPath = Path.Combine(_opts.ChangeLogPath, productName?.Trim() + " " + changelogFileName);
                    hasChangelogForFile = File.Exists(changelogPath);
                    if (!hasChangelogForFile)
                    {
                        // make one more last, last ditch effort if user doesn't want the space in there
                        changelogPath = Path.Combine(_opts.ChangeLogPath, productName?.Trim() + changelogFileName);
                        hasChangelogForFile = File.Exists(changelogPath);
                    }
                }
            }

            var changelogSignature = string.Empty;

            if (hasChangelogForFile)
            {
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Change log for version {ProductVersion} was successfully found: {ChangelogFilePath}", productVersion, changelogPath);
                }

                using var changelogStream = File.OpenRead(changelogPath);
                changelogSignature = _signatureManager.GetSignatureForFile(changelogStream);
                changelogFileName = Path.GetFileName(changelogPath); // use whatever filename was found
            }
            if (useChangelogs && !hasChangelogForFile)
            {
                _logger.LogWarning("Unable to find change log for {ProductVersion}. The app cast will still be generated, but without a change log for this version.", productVersion);
            }

            using var fileStream = File.OpenRead(binaryFileInfo.FullName);
            var productVersionLastDotIndex = productVersion.Version?.LastIndexOf('.') ?? -1;
            var item = new AppCastItem()
            {
                Title = itemTitle?.Trim(),
                DownloadLink = remoteUpdateFile?.Trim(),
                Version = fullProductVersionString?.Trim(),
                ShortVersion = productVersion.Version,
                PublicationDate = binaryFileInfo.CreationTime,
                UpdateSize = binaryFileInfo.Length,
                Description = string.Empty,
                DownloadSignature = _signatureManager.KeysProvider.KeysExist() ? _signatureManager.GetSignatureForFile(fileStream) : null,
                OperatingSystem = _opts.OperatingSystem?.Trim(),
                MIMEType = MimeTypes.GetMimeType(binaryFileInfo.Name),
                Channel = channel,
            };

            if (hasChangelogForFile)
            {
                if (!string.IsNullOrWhiteSpace(_opts.ChangeLogUrl))
                {
                    item.ReleaseNotesSignature = changelogSignature;
                    item.ReleaseNotesLink = Path.Combine(_opts.ChangeLogUrl, changelogFileName).Trim();
                }
                else
                {
                    item.Description = File.ReadAllText(changelogPath).Trim();
                }
            }
            return item;
        }

        /// <summary>
        /// Gets the path to the app cast output file. If desiredOutputDirectory is
        /// null/whitespace, uses sourceBinaryDirectory as the output location instead.
        /// Does not check to see if the directory exists!
        /// </summary>
        /// <param name="desiredOutputDirectory"></param>
        /// <param name="sourceBinaryDirectory"></param>
        /// <param name="appCastFileName">file name for output w/o extension or . for extension</param>
        /// <returns></returns>
        public string GetPathToAppCastOutput(string? desiredOutputDirectory, string sourceBinaryDirectory, string appCastFileName = "appcast")
        {
            if (string.IsNullOrWhiteSpace(desiredOutputDirectory))
            {
                desiredOutputDirectory = sourceBinaryDirectory;
            }
            return Path.Combine(desiredOutputDirectory,
                appCastFileName.Trim().Trim('.') + "." + GetAppCastExtension());
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sourceBinaryDirectory"></param>
        /// <returns>items, product name</returns>
        public (List<AppCastItem>? Items, string? ProductName) LoadAppCastItemsAndProductName(string sourceBinaryDirectory, bool useExistingAppCastItems, Func<Stream> streamProvider, string? singleFileToAddToAppCast = null)
        {
            var items = new List<AppCastItem>();
            var dirFileSearches = GetSearchExtensionsFromString(_opts.Extensions ?? string.Empty);

            var binaries = new List<string>();

            if (string.IsNullOrWhiteSpace(singleFileToAddToAppCast))
            {
                binaries = [.. FindBinaries(sourceBinaryDirectory, dirFileSearches, _opts.SearchBinarySubDirectories)];

                if (binaries.Count == 0)
                {
                    _logger.LogWarning("No files found matching extensions -- {Extensions} -- in {SourceBinaryDirectory}", string.Join(",", dirFileSearches), sourceBinaryDirectory);

                    return (null, null);
                }
            }
            else
            {
                if (File.Exists(singleFileToAddToAppCast))
                {
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Using single file at path {FilePath}", singleFileToAddToAppCast);
                    }

                    binaries.Add(singleFileToAddToAppCast);
                }
                else
                {
                    _logger.LogWarning("No file found at path {FilePath}", singleFileToAddToAppCast);

                    return (null, null);
                }
            }

            if (_opts.OperatingSystem != null && !string.IsNullOrWhiteSpace(_opts.OperatingSystem) &&
                !_operatingSystems.Any(_opts.OperatingSystem.Contains))
            {
                _logger.LogError("Invalid operating system: {OperatingSystem}", _opts.OperatingSystem);

                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Valid options must contain one of the following strings: {OperatingSystems}", string.Join(", ", _operatingSystems));
                }

                return (null, null);
            }

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Operating System: {OperatingSystem}", _opts.OperatingSystem);
            }

            if (string.IsNullOrWhiteSpace(singleFileToAddToAppCast))
            {
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Searching: {SourceBinaryDirectory}", sourceBinaryDirectory);
                    _logger.LogInformation("Found {FileCount} {FileExtensions} file(s)", binaries.Count, string.Join(",", dirFileSearches));
                }
            }
            else
            {
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Found {FileCount} file at {FilePath}", binaries.Count, singleFileToAddToAppCast);
                }
            }

            try
            {
                var productName = _opts.ProductName;

                if (useExistingAppCastItems)
                {
                    _logger.LogInformation("Grabbing items from existing app cast...");

                    try
                    {
                        using Stream stream = streamProvider();

                        (List<AppCastItem> Items, string? ProductName) = GetItemsAndProductNameFromExistingAppCast(stream, _opts.OverwriteOldItemsInAppcast);

                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("Found {ExistingItemCount} pre-existing item(s) in a previously created app cast and are being added to the output", Items.Count);
                        }

                        items.AddRange(Items);

                        if (!string.IsNullOrWhiteSpace(ProductName))
                        {
                            productName = ProductName;
                        }
                    }
                    catch (Exception e)
                    {
                        _logger.LogError(e, "Error reading previous app cast. Not using it for any items...");
                    }
                }

                var usesChangelogs = !string.IsNullOrWhiteSpace(_opts.ChangeLogPath) && Directory.Exists(_opts.ChangeLogPath);
                var hasUsedOverrideVersion = false;

                foreach (var binary in binaries)
                {
                    var fileInfo = new FileInfo(binary);
                    string? productVersion = GetVersionForBinary(fileInfo, _opts.FileExtractVersion, _opts.SourceBinaryDirectory ?? ".", GetExtensionsFromString(_opts.Extensions ?? string.Empty));

                    if (!string.IsNullOrWhiteSpace(productVersion))
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("Found a binary with version {ProductVersion}", productVersion);
                        }
                    }

                    if (productVersion == null && !string.IsNullOrWhiteSpace(_opts.FileVersion))
                    {
                        if (hasUsedOverrideVersion)
                        {
                            throw new NetSparkleException("More than 1 binary found that did not have a file version, and the file version parameter was set. This is not an allowed configuration since the app cast generator does not know which binary to apply the version to.");
                        }

                        productVersion = _opts.FileVersion;
                        hasUsedOverrideVersion = true;

                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("Using product version from command line of {ProductVersion}", productVersion);
                        }
                    }
                    if (productVersion == null)
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("Skipping {Binary} because it has no product version...", binary);
                        }

                        continue;
                    }

                    var semVerLikeVersion = SemVerLike.Parse(productVersion);

                    var itemFoundInAppcast = items.Where(x => x.SemVerLikeVersion != null && x.SemVerLikeVersion.Equals(semVerLikeVersion) && x.OperatingSystem == _opts.OperatingSystem?.Trim()).FirstOrDefault();

                    if (itemFoundInAppcast != null && _opts.OverwriteOldItemsInAppcast)
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("Removing existing app cast item with version {SemVerLikeVersion} so we can add the version on disk to the app cast...", semVerLikeVersion);
                        }

                        items.Remove(itemFoundInAppcast); // remove old item.
                        itemFoundInAppcast = null;
                    }

                    if (itemFoundInAppcast == null)
                    {
                        var item = CreateAppCastItemFromFile(fileInfo, productName ?? string.Empty, semVerLikeVersion, usesChangelogs, _opts.ChangeLogFileNamePrefix, _opts.Channel);

                        if (item != null)
                        {
                            if (_logger.IsEnabled(LogLevel.Information))
                            {
                                _logger.LogInformation("Adding item to app cast with title: {Title}, version: {Version}, operating system: {OperatingSystem}", item.Title, item.Version, item.OperatingSystem);
                            }

                            items.Add(item);
                        }
                    }
                    else
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("An app cast item with version {SemVerLikeVersion} is already in the file, not adding it again...", semVerLikeVersion);
                        }
                    }
                }

                // order the list by version descending -- helpful when reparsing app cast to make sure things stay in order
                items.Sort((a, b) => b.SemVerLikeVersion.CompareTo(a.SemVerLikeVersion));

                // mark critical items as critical
                var criticalVersions = _opts.CriticalVersions?.Split(",").ToList()
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct();

                if (criticalVersions != null)
                {
                    foreach (var item in items)
                    {
                        if (criticalVersions.Contains(item.SemVerLikeVersion.ToString()))
                        {
                            item.IsCriticalUpdate = true;
                        }
                    }
                }

                return (items, productName);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Error generating app cast file");
            }

            return (null, null);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="appCastFileName"></param>
        /// <param name="signatureFileExtension"></param>
        /// <returns>true if signature file written; false otherwise</returns>
        public bool CreateSignatureFile(string appCastFileName, string? signatureFileExtension)
        {
            if (_signatureManager.KeysProvider.KeysExist())
            {
                var appCastFileInfo = new FileInfo(appCastFileName);
                var extension = signatureFileExtension?.TrimStart('.') ?? "signature";
                var signatureFileName = $"{appCastFileName}.{extension}";

                using var stream = appCastFileInfo.OpenRead();

                var signature = _signatureManager.GetSignatureForFile(stream);

                stream.Position = 0;

                var result = _signatureManager.VerifySignature(stream, signature ?? string.Empty);

                if (result)
                {
                    File.WriteAllText(signatureFileName, signature);

                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Wrote {SignatureFileName}", signatureFileName);
                    }

                    return true;
                }
                else
                {
                    _logger.LogError("Failed to verify {SignatureFileName}", signatureFileName);
                }
            }
            else
            {
                _logger.LogWarning("Skipped generating signature. Generate keys with --generate-keys");
            }

            return false;
        }
    }
}
