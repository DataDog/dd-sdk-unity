// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Datadog.Unity.Core;
using Datadog.Unity.Logs;
using NSubstitute;
using NUnit.Framework;

namespace Datadog.Unity.Flags.Tests
{
    public class FlagsCacheFileStoreTests
    {
        private const string Client = "default";

        private string _root;
        private string _directory;
        private IInternalLogger _logger;
        private FlagsCacheFileStore _store;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "dd-flags-cache-" + Guid.NewGuid().ToString("N"));
            _directory = Path.Combine(_root, "flags");
            _logger = Substitute.For<IInternalLogger>();
            _store = new FlagsCacheFileStore(_directory, _logger);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void ReadWithoutAnEntryReturnsNull()
        {
            Assert.IsNull(_store.Read(Client));
            Assert.IsFalse(Directory.Exists(_directory), "A read must not create files");
            Assert.IsEmpty(_logger.ReceivedCalls());
        }

        [Test]
        public void EntryIsReadableAfterARestart()
        {
            Assert.IsTrue(_store.Write(Client, Entry("first")));

            var restored = new FlagsCacheFileStore(_directory, _logger).Read(Client);

            AssertEntry("first", restored);
        }

        [Test]
        public void WriteReplacesTheEntryAndLeavesOneFile()
        {
            _store.Write(Client, Entry("first"));
            Assert.IsTrue(_store.Write(Client, Entry("second")));

            AssertEntry("second", _store.Read(Client));
            Assert.AreEqual(1, Directory.GetFiles(_directory).Length);
        }

        [Test]
        public void EachClientHasItsOwnEntry()
        {
            var names = new[] { Client, "Default", "../escape", "a/b", "a:b*?", string.Empty, new string('n', 500) };
            foreach (var name in names)
            {
                Assert.IsTrue(_store.Write(name, Entry("for " + name)));
            }

            foreach (var name in names)
            {
                AssertEntry("for " + name, _store.Read(name));
            }

            Assert.AreEqual(names.Length, Directory.GetFiles(_directory).Length);
        }

        [Test]
        [TestCase("")]
        [TestCase("{\"formatVersion\":1,\"scope\":\"s")]
        [TestCase("[]")]
        [TestCase("{\"formatVersion\":\"1\"}")]
        [TestCase("{\"formatVersion\":99999999999999999999}")]
        [TestCase("{\"formatVersion\":2} trailing")]
        public void InvalidFileIsDeletedAndReported(string content)
        {
            WriteRaw(content);

            Assert.IsNull(_store.Read(Client));

            Assert.IsFalse(File.Exists(_store.GetPath(Client)));
            _logger.Received(1).TelemetryError(
                Arg.Is<string>(m => !m.Contains(_root)), Arg.Is<string>(s => s == null), Arg.Is<string>(k => !k.Contains(_root)));
        }

        [Test]
        public void TruncatedFileIsInvalid()
        {
            _store.Write(Client, Entry("first"));
            var content = File.ReadAllText(_store.GetPath(Client));

            for (var length = 0; length < content.Length; length += 7)
            {
                WriteRaw(content.Substring(0, length));
                Assert.IsNull(_store.Read(Client), $"Length {length}");
            }
        }

        [Test]
        public void FileFromANewerSdkIsKept()
        {
            WriteRaw("{\"formatVersion\":2}");

            Assert.IsNull(_store.Read(Client));

            Assert.IsTrue(File.Exists(_store.GetPath(Client)));
            Assert.IsEmpty(_logger.ReceivedCalls());
        }

        [Test]
        public void TooLargeEntryIsNotWrittenAndKeepsThePreviousOne()
        {
            _store.Write(Client, Entry("first"));
            var size = (int)new FileInfo(_store.GetPath(Client)).Length;
            var limited = new FlagsCacheFileStore(_directory, _logger, maxFileBytes: size);

            Assert.IsFalse(limited.Write(Client, Entry("first and more")));

            AssertEntry("first", limited.Read(Client));
        }

        [Test]
        public void TooLargeFileIsDeleted()
        {
            _store.Write(Client, Entry("first"));
            var size = (int)new FileInfo(_store.GetPath(Client)).Length;
            var limited = new FlagsCacheFileStore(_directory, _logger, maxFileBytes: size - 1);

            Assert.IsNull(limited.Read(Client));

            Assert.IsFalse(File.Exists(_store.GetPath(Client)));
        }

        [Test]
        public void WriteErrorIsContained()
        {
            // A file where the directory should be makes every write fail.
            Directory.CreateDirectory(_root);
            File.WriteAllText(_directory, "not a directory");

            Assert.IsFalse(_store.Write(Client, Entry("first")));
            Assert.IsNull(_store.Read(Client));
            Assert.DoesNotThrow(() => _store.DeleteAll());

            _logger.DidNotReceive().Log(Arg.Any<DdLogLevel>(), Arg.Is<string>(m => m.Contains(_root)));
        }

        [Test]
        public void FailedReplaceLeavesNoTemporaryFile()
        {
            // A directory at the target path lets the temporary write succeed and the replace fail.
            Directory.CreateDirectory(_store.GetPath(Client));

            Assert.IsFalse(_store.Write(Client, Entry("first")));

            Assert.IsEmpty(Directory.GetFiles(_directory));
        }

        [Test]
        public void StoppedWriteKeepsThePreviousEntry()
        {
            _store.Write(Client, Entry("first"));
            var temporary = _store.GetPath(Client) + ".stopped.tmp";
            File.WriteAllText(temporary, "{\"formatVersion\":1,");

            AssertEntry("first", _store.Read(Client));

            _store.Write(Client, Entry("second"));
            Assert.IsTrue(File.Exists(temporary), "Another process can still be writing a recent file");

            File.SetLastWriteTimeUtc(temporary, DateTime.UtcNow.AddHours(-2));
            _store.Write(Client, Entry("third"));
            Assert.IsFalse(File.Exists(temporary));
            AssertEntry("third", _store.Read(Client));
        }

        [Test]
        public void DeleteAllRemovesEveryEntryAndOnlyThose()
        {
            _store.Write(Client, Entry("first"));
            _store.Write("other", Entry("first"));
            File.WriteAllText(_store.GetPath(Client) + ".stopped.tmp", string.Empty);
            var unrelated = Path.Combine(_directory, "unrelated.txt");
            File.WriteAllText(unrelated, string.Empty);

            _store.DeleteAll();

            CollectionAssert.AreEqual(new[] { unrelated }, Directory.GetFiles(_directory));
        }

        [Test]
        public void DeleteAllWithoutADirectoryDoesNothing()
        {
            _store.DeleteAll();

            Assert.IsEmpty(_logger.ReceivedCalls());
        }

        [Test]
        public void ReadsDuringWritesSeeOneCompleteEntry()
        {
            _store.Write(Client, Entry("0"));
            var reader = new FlagsCacheFileStore(_directory, _logger);

            var writes = Task.Run(() => Enumerable.Range(0, 100).All(i => _store.Write(Client, Entry(i.ToString()))));
            while (!writes.IsCompleted)
            {
                Assert.IsNotNull(reader.Read(Client));
            }

            Assert.IsTrue(writes.Result);
            AssertEntry("99", _store.Read(Client));
        }

        [Test]
        public void FileDoesNotContainTheRequestValues()
        {
            var context = new FlagsEvaluationContext(
                "secret-user", new System.Collections.Generic.Dictionary<string, object> { { "secret-name", "secret-value" } });
            var key = FlagsCacheKey.Create(DatadogSite.Us1, "secret-env", "secret-token", "https://secret.invalid", null, context);

            _store.Write("secret-client", FlagsCacheEntry.FromResponse(key, 5, Body("on", id: "secret-user")));

            var path = _store.GetPath("secret-client");
            StringAssert.DoesNotContain("secret", path);
            StringAssert.DoesNotContain("secret", File.ReadAllText(path));
        }

        private static FlagsCacheEntry Entry(string value) =>
            FlagsCacheEntry.FromResponse(new FlagsCacheKey("scope", "context", null), 5, Body(value));

        private static string Body(string value, string id = "user") =>
            "{\"data\":{\"id\":\"" + id + "\",\"attributes\":{\"flags\":{\"flag\":{\"variationType\":\"string\"," +
            "\"variationValue\":\"" + value + "\",\"doLog\":false}}}}}";

        private static void AssertEntry(string expected, FlagsCacheEntry entry)
        {
            Assert.IsNotNull(entry);
            Assert.AreEqual(Entry(expected).Response, entry.Response);
        }

        private void WriteRaw(string content)
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(_store.GetPath(Client), content);
        }
    }
}
