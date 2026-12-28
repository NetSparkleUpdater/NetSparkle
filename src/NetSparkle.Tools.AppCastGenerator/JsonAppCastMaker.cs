using Microsoft.Extensions.Logging;
using NetSparkleUpdater.AppCastHandlers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NetSparkleUpdater.AppCastGenerator
{
    public class JsonAppCastMaker : AppCastMaker
    {
        public JsonAppCastMaker(ILogger<JsonAppCastMaker> logger, SignatureManager signatureManager, Options options) : base(logger, signatureManager, options)
        {
            HumanReadableOutput = options.HumanReadableOutput;
        }

        /// <summary>
        /// True if output should be human readable (indents, newslines). 
        /// False by default.
        /// </summary>
        public bool HumanReadableOutput { get; set; }

        /// <inheritdoc/>
        public override string GetAppCastExtension()
        {
            return "json";
        }

        /// <inheritdoc/>
        public override (List<AppCastItem> Items, string? ProductName) GetItemsAndProductNameFromExistingAppCast(Stream stream, bool overwriteOldItemsInAppcast)
        {
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Parsing existing app cast");
            }

            var items = new List<AppCastItem>();
            string? productName = null;

            try
            {
                var generator = new JsonAppCastGenerator(_logger);
                var appCast = generator.DeserializeAppCastWithoutSorting(stream);

                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Deserializing app cast from JSON file...{Title} = title", appCast.Title);
                }

                productName = appCast.Title;

                foreach (var currentItem in appCast.Items)
                {
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Found an item in the app cast: version {Version} (short version = {ShortVersion}; title = {Title}) -- os = {OperatingSystem}",
                            currentItem.Version, currentItem.ShortVersion, currentItem.OperatingSystem, currentItem.Title);
                    }

                    var itemFound = items.Where(x => x.Version != null && x.Version == currentItem.Version?.Trim() && x.OperatingSystem == currentItem.OperatingSystem?.Trim()).FirstOrDefault();

                    if (itemFound == null)
                    {
                        items.Add(currentItem);
                    }
                    else
                    {
                        _logger.LogWarning("Duplicate item with version {Version} found in app cast. This is likely an invalid state" +
                            " and you should fix your app cast so that it does not have duplicate items.", currentItem.Version);

                        if (overwriteOldItemsInAppcast)
                        {
                            items.Remove(itemFound); // remove old item.
                            items.Add(currentItem);

                            if (_logger.IsEnabled(LogLevel.Information))
                            {
                                _logger.LogInformation("Overwriting old item (title: {FoundTitle}, version: {FoundVersion}) with newly found one with title {CurrentTitle} and version {CurrentVersion}...", itemFound.Title, itemFound.Version, currentItem.Title, currentItem.Version);
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Error reading previous app cast. Not using it for any items...");

                return ([], null);
            }

            items.Sort((a, b) =>
            {
                if (a.Version == null && b.Version == null)
                {
                    return 0;
                }

                if (a.Version != null && b.Version == null)
                {
                    return -1;
                }

                if (a.Version == null && b.Version != null)
                {
                    return 1;
                }

                return b.Version?.CompareTo(a.Version) ?? 0;
            });

            return (items, productName);
        }

        /// <inheritdoc/>
        public override void SerializeItems(List<AppCastItem> items, string applicationTitle, Stream stream)
        {
            var jsonGenerator = new JsonAppCastGenerator()
            {
                HumanReadableOutput = HumanReadableOutput
            };

            var appCast = new AppCast()
            {
                Items = items,
                Title = applicationTitle,
                Link = _opts.AppCastLink,
                Description = _opts.AppCastDescription,
                Language = "en"
            };

            jsonGenerator.SerializeAppCast(appCast, stream);
        }
    }
}
