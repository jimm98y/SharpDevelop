// Copyright (c) 2014 AlphaSierraPapa for the SharpDevelop Team
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy of this
// software and associated documentation files (the "Software"), to deal in the Software
// without restriction, including without limitation the rights to use, copy, modify, merge,
// publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons
// to whom the Software is furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all copies or
// substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
// INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
// PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE
// FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
// OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.

using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

using Microsoft.Build.Locator;

using ICSharpCode.Core;
using ICSharpCode.SharpDevelop.Gui;
using ICSharpCode.SharpDevelop.Workbench;
using ICSharpCode.SharpDevelop.Logging;
using ICSharpCode.SharpDevelop.Project;
using ICSharpCode.SharpDevelop.Sda;

namespace ICSharpCode.SharpDevelop.Startup
{
	/// <summary>
	/// This Class is the Core main class, it starts the program.
	/// </summary>
	static class SharpDevelopMain
	{
		static string[] commandLineArgs = null;
		
		/// <summary>
		/// Outcome of <see cref="RegisterMSBuild"/>, reported once logging is available.
		/// Registration happens before LoggingService may be touched, so the message
		/// cannot be written at the time it is produced.
		/// </summary>
		static string msbuildRegistrationMessage;
		static bool msbuildRegistrationFailed;
		
		public static string[] CommandLineArgs {
			get {
				return commandLineArgs;
			}
		}
		
		static bool UseExceptionBox {
			get {
				#if DEBUG
				if (Debugger.IsAttached) return false;
				#endif
				foreach(string arg in commandLineArgs) {
					if (arg.Contains("noExceptionBox")) return false;
				}
				return true;
			}
		}
		
		/// <summary>
		/// Starts the core of SharpDevelop.
		/// </summary>
		[STAThread()]
		public static void Main(string[] args)
		{
			// MUST be the first thing that happens in the process. See RegisterMSBuild().
			RegisterMSBuild();
			
			commandLineArgs = args; // Needed by UseExceptionBox
			
			// Do not use LoggingService here (see comment in Run(string[]))
			if (UseExceptionBox) {
				try {
					Run();
				} catch (Exception ex) {
					try {
						HandleMainException(ex);
					} catch (Exception loadError) {
						// HandleMainException can throw error when log4net is not found
						MessageBox.Show(loadError.ToString(), "Critical error (Logging service defect?)");
					}
				}
			} else {
				Run();
			}
		}
		
		/// <summary>
		/// Locates a real .NET SDK MSBuild and registers it as this process's toolset.
		/// </summary>
		/// <remarks>
		/// SharpDevelop hosts MSBuild in-process to evaluate and build the user's projects.
		/// On .NET Framework the toolset came from the registry; on modern .NET nothing is
		/// registered by default, so $(MSBuildToolsPath) resolves to the application
		/// directory and every import of Microsoft.CSharp.targets fails - meaning no
		/// solution can be loaded or built.
		///
		/// Two constraints shape this method:
		///
		///  - It must run before ANY Microsoft.Build type is touched. MSBuildLocator
		///    installs an assembly resolver and refuses to register once MSBuild is
		///    loaded. SharpDevelop references Microsoft.Build widely, so registration is
		///    isolated in its own [MethodImpl(NoInlining)] method: were it inlined into
		///    Main, the JIT could resolve MSBuild references while compiling Main and
		///    load the assemblies before this code ever runs.
		///
		///  - It must not use LoggingService, for the same reason Run() does not - that
		///    would load ICSharpCode.Core and log4net before the splash screen is up.
		///    The outcome is stashed and reported later from RunApplication().
		///
		/// The MSBuild PackageReferences are marked ExcludeAssets="runtime" so that the
		/// assemblies resolved here - which are versioned together with the SDK's targets
		/// and tasks - are the only ones present at runtime.
		///
		/// Failure is deliberately non-fatal: the IDE remains usable as an editor, and a
		/// clear log entry beats refusing to start.
		/// </remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		static void RegisterMSBuild()
		{
			try {
				if (MSBuildLocator.IsRegistered)
					return;
				
				// QueryVisualStudioInstances only reports SDKs matching the running
				// runtime's major version unless AllowQueryAllRuntimeVersions is set.
				// That default is what we want: SharpDevelop runs on .NET 10, so it
				// loads MSBuild out of a .NET 10 SDK.
				var instance = MSBuildLocator.QueryVisualStudioInstances()
					.OrderByDescending(i => i.Version)
					.FirstOrDefault();
				
				if (instance == null) {
					msbuildRegistrationFailed = true;
					msbuildRegistrationMessage =
						"No .NET SDK was found, so MSBuild could not be registered. " +
						"Opening or building projects will not work. Install the .NET SDK.";
					return;
				}
				
				MSBuildLocator.RegisterInstance(instance);
				msbuildRegistrationMessage = string.Format(
					"Registered MSBuild {0} from {1} (discovered via {2}).",
					instance.Version, instance.MSBuildPath, instance.DiscoveryType);
			} catch (Exception ex) {
				// Never let this stop the IDE from starting.
				msbuildRegistrationFailed = true;
				msbuildRegistrationMessage = "MSBuild registration failed. Opening or " +
					"building projects will not work. " + ex;
			}
		}
		
		static void HandleMainException(Exception ex)
		{
			LoggingService.Fatal(ex);
			try {
				Application.Run(new ExceptionBox(ex, "Unhandled exception terminated SharpDevelop", true));
			} catch {
				MessageBox.Show(ex.ToString(), "Critical error (cannot use ExceptionBox)");
			}
		}
		
		static void Run()
		{
			// DO NOT USE LoggingService HERE!
			// LoggingService requires ICSharpCode.Core.dll and log4net.dll
			// When a method containing a call to LoggingService is JITted, the
			// libraries are loaded.
			// We want to show the SplashScreen while those libraries are loading, so
			// don't call LoggingService.
			
			#if DEBUG
			Control.CheckForIllegalCrossThreadCalls = true;
			#endif
			bool noLogo = false;
			
			Application.SetCompatibleTextRenderingDefault(false);
			SplashScreenForm.SetCommandLineArgs(commandLineArgs);
			
			foreach (string parameter in SplashScreenForm.GetParameterList()) {
				if ("nologo".Equals(parameter, StringComparison.OrdinalIgnoreCase))
					noLogo = true;
			}
			
			if (!CheckEnvironment())
				return;
			
			if (!noLogo) {
				SplashScreenForm.ShowSplashScreen();
			}
			try {
				RunApplication();
			} finally {
				if (SplashScreenForm.SplashScreen != null) {
					SplashScreenForm.SplashScreen.Dispose();
				}
			}
		}
		
		static bool CheckEnvironment()
		{
			// .NET 10 port: this used to probe the .NET Framework registry key for 4.5
			// (DotnetDetection.IsDotnet45Installed). SharpDevelop now runs ON .NET 10, so
			// the runtime it needs is present by construction - and on a machine without
			// .NET Framework installed (e.g. Windows on ARM) that probe fails and would
			// abort startup.
			//
			// DotnetDetection is deliberately left untouched: it still reports which
			// .NET Framework versions are installed, which the project system uses to
			// decide the target frameworks a user may build against.
			if (Environment.Version.Major < 10) {
				MessageBox.Show("This version of SharpDevelop requires .NET 10. You are using: " + Environment.Version, "SharpDevelop");
				return false;
			}
			// Work around a WPF issue when %WINDIR% is set to an incorrect path
			string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows, Environment.SpecialFolderOption.DoNotVerify);
			if (Environment.GetEnvironmentVariable("WINDIR") != windir) {
				Environment.SetEnvironmentVariable("WINDIR", windir);
			}
			return true;
		}
		
		static void RunApplication()
		{
			// The output encoding differs based on whether SharpDevelop is a console app (debug mode)
			// or Windows app (release mode). Because this flag also affects the default encoding
			// when reading from other processes' standard output, we explicitly set the encoding to get
			// consistent behaviour in debug and release builds of SharpDevelop.
			
			#if DEBUG
			// Console apps use the system's OEM codepage, windows apps the ANSI codepage.
			// We'll always use the Windows (ANSI) codepage.
			try {
				Console.OutputEncoding = System.Text.Encoding.Default;
			} catch (IOException) {
				// can happen if SharpDevelop doesn't have a console
			}
			#endif
			
			LoggingService.Info("Starting SharpDevelop...");
			
			// Produced before logging was available - see RegisterMSBuild().
			if (msbuildRegistrationMessage != null) {
				if (msbuildRegistrationFailed)
					LoggingService.Error(msbuildRegistrationMessage);
				else
					LoggingService.Info(msbuildRegistrationMessage);
			}
			try {
				StartupSettings startup = new StartupSettings();
				#if DEBUG
				startup.UseSharpDevelopErrorHandler = UseExceptionBox;
				#endif
				
				Assembly exe = typeof(SharpDevelopMain).Assembly;
				startup.ApplicationRootPath = Path.Combine(Path.GetDirectoryName(exe.Location), "..");
				startup.AllowUserAddIns = true;
				
				string configDirectory = ConfigurationManager.AppSettings["settingsPath"];
				if (String.IsNullOrEmpty(configDirectory)) {
					startup.ConfigDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
					                                       "ICSharpCode/SharpDevelop" + RevisionClass.Major);
				} else {
					startup.ConfigDirectory = Path.Combine(Path.GetDirectoryName(exe.Location), configDirectory);
				}
				
				startup.DomPersistencePath = ConfigurationManager.AppSettings["domPersistencePath"];
				if (string.IsNullOrEmpty(startup.DomPersistencePath)) {
					startup.DomPersistencePath = Path.Combine(Path.GetTempPath(), "SharpDevelop" + RevisionClass.Major + "." + RevisionClass.Minor);
					#if DEBUG
					startup.DomPersistencePath = Path.Combine(startup.DomPersistencePath, "Debug");
					#endif
				} else if (startup.DomPersistencePath == "none") {
					startup.DomPersistencePath = null;
				}
				
				startup.AddAddInsFromDirectory(Path.Combine(startup.ApplicationRootPath, "AddIns"));
				
				// allows testing addins without having to install them
				foreach (string parameter in SplashScreenForm.GetParameterList()) {
					if (parameter.StartsWith("addindir:", StringComparison.OrdinalIgnoreCase)) {
						startup.AddAddInsFromDirectory(parameter.Substring(9));
					}
				}
				
				SharpDevelopHost host = new SharpDevelopHost(AppDomain.CurrentDomain, startup);
				
				string[] fileList = SplashScreenForm.GetRequestedFileList();
				if (fileList.Length > 0) {
					if (LoadFilesInPreviousInstance(fileList)) {
						LoggingService.Info("Aborting startup, arguments will be handled by previous instance");
						return;
					}
				}
				
				host.BeforeRunWorkbench += delegate {
					if (SplashScreenForm.SplashScreen != null) {
						// .NET 8+ introduced System.Reflection.MethodInvoker, so the simple
						// name is now ambiguous with the WinForms delegate.
						SplashScreenForm.SplashScreen.BeginInvoke(new System.Windows.Forms.MethodInvoker(SplashScreenForm.SplashScreen.Dispose));
						SplashScreenForm.SplashScreen = null;
					}
				};
				
				WorkbenchSettings workbenchSettings = new WorkbenchSettings();
				workbenchSettings.RunOnNewThread = false;
				for (int i = 0; i < fileList.Length; i++) {
					workbenchSettings.InitialFileList.Add(fileList[i]);
				}
				SDTraceListener.Install();
				host.RunWorkbench(workbenchSettings);
			} finally {
				LoggingService.Info("Leaving RunApplication()");
			}
		}
		
		static bool LoadFilesInPreviousInstance(string[] fileList)
		{
			try {
				foreach (string file in fileList) {
					if (SD.ProjectService.IsSolutionOrProjectFile(FileName.Create(file))) {
						return false;
					}
				}
				return SingleInstanceHelper.OpenFilesInPreviousInstance(fileList);
			} catch (Exception ex) {
				LoggingService.Error(ex);
				return false;
			}
		}
	}
}
