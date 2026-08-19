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

using ICSharpCode.SharpDevelop.Project;

namespace ICSharpCode.Data.EDMDesigner.Core.IO
{
	/// <summary>
	/// Custom tool that generated the .Designer.cs behind an .edmx model.
	/// </summary>
	/// <remarks>
	/// .NET 10 port: DISABLED - this is a genuine platform removal, not a shortcut.
	///
	/// The generator was built on System.Data.Entity.Design (EntityCodeGenerator,
	/// LanguageOption) and System.Data.Metadata.Edm (EdmSchemaError). Those live in
	/// System.Data.Entity.Design.dll / System.Data.Entity.dll, which are .NET Framework
	/// only - the EDMX-based designer pipeline was never carried forward. EF Core
	/// scaffolds from a database or from code, and has no EDMX conceptual model, so
	/// restoring this is a reimplementation against a different model, not a retarget.
	///
	/// The class itself is kept because ICSharpCode.Data.addin registers it by name
	/// (CustomTool id="EntityModelCodeGenerator"); removing the type would break codon
	/// resolution and disable the whole add-in.
	///
	/// CustomToolsService.RunCustomTool catches exceptions from GenerateCode, logs them
	/// and reports them in the message view, so throwing here surfaces a clear message
	/// to the user instead of taking the IDE down.
	///
	/// The original implementation is preserved in this file's git history and in
	/// EntityModelCodeGenerator.cs.legacy next to it.
	/// </remarks>
	public class EntityModelCodeGenerator : IO, ICustomTool
	{
		public void GenerateCode(FileProjectItem item, CustomToolContext context)
		{
			throw new NotSupportedException(
				"Generating code from an .edmx model is not available on .NET 10. " +
				"The generator relied on System.Data.Entity.Design, which is .NET Framework only.");
		}
	}
}
