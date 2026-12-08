using System;
using System.IO;
using MelonLoader.Utils;

namespace MelonLoader.Il2CppAssemblyGenerator.RecRoom
{
	internal static class MetadataPreparer
	{
		internal static string GameMetadataPath
		{
			get
			{
				return Path.Combine(MelonEnvironment.Il2CppDataDirectory, "Metadata", "global-metadata.dat");
			}
		}

		private static string OutputPath
		{
			get
			{
				return Path.Combine(Core.BasePath, "global-metadata.deobfuscated.dat");
			}
		}

		public static string Prepare()
		{
			string source = MetadataPreparer.GameMetadataPath;
			if (!File.Exists(source))
			{
				return null;
			}
			byte[] raw;
			try
			{
				using (FileStream stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Write | FileShare.Delete))
				{
					raw = new byte[stream.Length];
					int got;
					for (int read = 0; read < raw.Length; read += got)
					{
						got = stream.Read(raw, read, raw.Length - read);
						if (got <= 0)
						{
							break;
						}
					}
				}
			}
			catch (Exception)
			{
				return null;
			}
			DeobfuscationResult result;
			try
			{
				result = MetadataDeobfuscator.Deobfuscate(raw);
			}
			catch (MetadataDeobfuscationException)
			{
				return null;
			}
			if (!result.ChangedAnything)
			{
				return null;
			}
			string text;
			try
			{
				string outputPath = MetadataPreparer.OutputPath;
				Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
				File.WriteAllBytes(outputPath, result.Data);
				text = outputPath;
			}
			catch (Exception)
			{
				text = null;
			}
			return text;
		}

		public static void Cleanup()
		{
			try
			{
				if (File.Exists(MetadataPreparer.OutputPath))
				{
					File.Delete(MetadataPreparer.OutputPath);
				}
			}
			catch (Exception)
			{
			}
		}

		private const string OutputFileName = "global-metadata.deobfuscated.dat";
	}
}
