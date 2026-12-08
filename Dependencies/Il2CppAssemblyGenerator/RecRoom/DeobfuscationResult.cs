using System;

namespace MelonLoader.Il2CppAssemblyGenerator.RecRoom
{
	internal readonly struct DeobfuscationResult
	{
		public DeobfuscationResult(byte[] data, bool headerRebuilt, int repairedModules, int moduleNameIndex, int version)
		{
			this.Data = data;
			this.HeaderRebuilt = headerRebuilt;
			this.RepairedModules = repairedModules;
			this.ModuleNameIndex = moduleNameIndex;
			this.Version = version;
		}

		public byte[] Data { get; }

		public bool HeaderRebuilt { get; }

		public int RepairedModules { get; }

		public int ModuleNameIndex { get; }

		public int Version { get; }

		public bool ChangedAnything
		{
			get
			{
				return this.HeaderRebuilt || this.RepairedModules > 0;
			}
		}
	}
}
