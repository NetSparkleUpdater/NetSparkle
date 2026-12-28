using Microsoft.Extensions.Logging;
using NetSparkleUpdater.AppCastHandlers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace NetSparkleUpdater.AppCastGenerator
{
    public class XMLAppCastMaker : AppCastMaker
    {
        /// <summary>
        /// Sparkle XML namespace
        /// </summary>
        public static readonly XNamespace SparkleNamespace = "http://www.andymatuschak.org/xml-namespaces/sparkle";

        public XMLAppCastMaker(ILogger<XMLAppCastMaker> logger, SignatureManager signatureManager, Options options) : base(logger, signatureManager, options)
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
            return "xml";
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
                using var reader = new StreamReader(stream);
                string data = reader.ReadToEnd();

                XDocument doc = XDocument.Parse(data);

                // for any .xml file, there is a product name - we can pull this out automatically when there is just one channel.
                List<XElement> allTitles = doc.Root?.Element("channel")?.Elements("title")?.ToList() ?? [];

                if (allTitles.Count == 1 && !string.IsNullOrWhiteSpace(allTitles[0].Value))
                {
                    productName = allTitles[0].Value;

                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Using title in app cast: {ProductName}...", productName);
                    }
                }

                var docDescendants = doc.Descendants("item");
                var xmlGenerator = new XMLAppCastGenerator(_logger);

                foreach (var item in docDescendants)
                {
                    var currentItem = xmlGenerator.ReadAppCastItem(item);

                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Found an item in the app cast: version {Version} (short version = {ShortVersion}; title = {Title}) -- os = {OperatingSystem}",
                            currentItem.Version, currentItem.ShortVersion, currentItem.Title, currentItem.OperatingSystem);
                    }

                    var itemFound = items.FirstOrDefault(x => x.Version != null && x.Version == currentItem.Version?.Trim()
                        && x.OperatingSystem == currentItem.OperatingSystem?.Trim());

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

                            _logger.LogWarning("Overwriting old item with newly found one...");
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
            var xmlGenerator = new XMLAppCastGenerator()
            {
                HumanReadableOutput = HumanReadableOutput,
                OutputSignatureAttribute = _opts.UseEd25519SignatureAttributeForXml
                    ? XMLAppCastGenerator.Ed25519SignatureAttribute
                    : XMLAppCastGenerator.SignatureAttribute
            };

            var appCast = new AppCast()
            {
                Items = items,
                Title = applicationTitle,
                Link = _opts.AppCastLink,
                Description = _opts.AppCastDescription,
                Language = "en"
            };

            xmlGenerator.SerializeAppCast(appCast, stream);
        }
    }
}
