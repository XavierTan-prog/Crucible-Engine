/*************************************************************************
* \file:         ScriptRuntime.cpp
* \author:       Tan Chun Kwang Xavier (main author),
*                Jean David Vidal Cruzado (editor buttons)
* \par:          Email: chunkwangxavier.tan@digipen.edu,
*                Email: jeandavidvidal.c@digipen.edu
* \date          30 October 2026
* \version       1.0
* \brief         Implementation - see ScriptRuntime.h.
*
* \details
*    The Mono host. Related files:
*      ScriptInterop.h/.cpp   GcRoot, ManagedCallScope, string conversion
*      ScriptBindings.h/.cpp  registers the C++ functions C# can call
*      Bindings/ folder       one .cpp per binding (Log, Animator, ...)
*
*    Layout of this file:
*      1. Process-wide state and small helpers (paths, Mono log forwarding)
*      2. Reflection and method lookup helpers (finding classes/methods safely)
*      3. CallManaged: converts arguments, calls C#, converts the result
*      4. Public field read/write for the Inspector
*      5. ScriptRuntime::Impl: all owned Mono state
*      6. The public ScriptRuntime functions, in the same order as the header
*
**************************************************************************/
#include "Scripting/ScriptRuntime.h"
#include "Scripting/ScriptAnimatorBinding.h"
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Scripting/Bindings/EntityContext.h"
#include "Diagnostics/Logger.h"
#include "AssetPipe/Assetmanager.h"      // data assets: .asset files by guid
#include "Reflection/Serialization.h"     // data assets: DataAssetFile from JSON
#include "Input/InputActionIO.h"     // BindingIdToString, for a missing InputActionReference
#include "Input/InputActionSystem.h" // GetPathById: does an InputActionReference's action exist?
#include <cstdint>
#include <cmath>
#include <algorithm>
#include <bit>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <limits>
#include <map>
#include <optional>
#include <set>
#include <mutex>
#include <stdexcept>
#include <thread>
#include <vector>
#include <utility>

// Mono SDK headers. They are only available when CMake enables Mono
// (CRUCIBLE_WITH_MONO=1); without it this file still compiles and every
// function reports that scripting is unavailable.
#if CRUCIBLE_WITH_MONO
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <Windows.h>
#include <mono/jit/jit.h>
#include <mono/metadata/assembly.h>
#include <mono/metadata/attrdefs.h>
#include <mono/metadata/blob.h>
#include <mono/metadata/class.h>
#include <mono/metadata/debug-helpers.h>
#include <mono/metadata/mono-config.h>
#include <mono/metadata/mono-gc.h>
#include <mono/metadata/loader.h>
#include <mono/metadata/object.h>
#include <mono/metadata/row-indexes.h>
#include <mono/metadata/reflection.h>
#include <mono/metadata/tokentype.h>
#include <mono/utils/mono-logger.h>
#include <mono/utils/mono-publib.h>
#endif

namespace Crucible
{
#if CRUCIBLE_WITH_MONO
	// GcRoot, ManagedCallScope, managedCallDepth, ToUtf16, FromManagedString
	using namespace ScriptingDetail;
#endif

	// ======================================================================
	// 1. Process-wide state and small helpers (only visible in this file)
	// ======================================================================
	namespace
	{
#if CRUCIBLE_WITH_MONO

		// Mono can be started only once per process and never restarted after
		// mono_jit_cleanup, so this tracks the whole process, not one ScriptRuntime.
		//   processRuntime     - has Mono never started, is it running, or is it finished?
		//   runtimeGate        - serialises Initialize/Shutdown
		//   runtimeOwnerThread - the thread that started Mono; all calls must use it
		// (managedCallDepth lives in ScriptInterop.h; binding adapters in Bindings/.)
		enum class ProcessRuntime
		{
			NeverStarted,
			Active,
			Finished
		};
		ProcessRuntime processRuntime = ProcessRuntime::NeverStarted;
		std::mutex runtimeGate;
		std::thread::id runtimeOwnerThread;

		/*********************************************************************
		 \brief  Final Mono shutdown (mono_jit_cleanup). Finalizers may run C# here,
		         so it counts as a managed call.
		 *********************************************************************/
		void CleanupDomain(MonoDomain* domain)
		{
			ManagedCallScope scope;
			mono_jit_cleanup(domain);
		}

		/*********************************************************************
		 \brief  Folder containing Editor.exe / the game exe. Relative script and Mono
		         paths are resolved against this, never the working directory.
		 *********************************************************************/
		std::filesystem::path ExecutableDirectory()
		{
			std::vector<wchar_t> buffer(512);
			for (;;)
			{
				const auto size =
				    GetModuleFileNameW(nullptr, buffer.data(), static_cast<DWORD>(buffer.size()));
				if (!size)
					throw std::runtime_error("Cannot locate the executable directory");
				if (size < buffer.size())
					return std::filesystem::path(std::wstring(buffer.data(), size)).parent_path();
				if (buffer.size() >= 32768)
					throw std::runtime_error("Executable path is too long");
				buffer.resize(buffer.size() * 2);
			}
		}

		/*********************************************************************
		 \brief  Converts a filesystem path to a UTF-8 std::string for Mono and logging.
		 *********************************************************************/
		/*********************************************************************
		 \brief  Reads a whole file into `bytes`. Used to load DLLs from memory, so
		         Mono never keeps the file open (see LoadAssembly).
		 \return false if the file cannot be read or is larger than 2 GB.
		 *********************************************************************/
		bool ReadFileBytes(const std::filesystem::path& file, std::vector<char>& bytes)
		{
			std::ifstream stream(file, std::ios::binary | std::ios::ate);
			if (!stream)
				return false;
			const auto size = static_cast<std::streamoff>(stream.tellg());
			if (size <= 0 || size > std::streamoff(std::numeric_limits<int32_t>::max()))
				return false;
			bytes.resize(static_cast<size_t>(size));
			stream.seekg(0);
			return static_cast<bool>(stream.read(bytes.data(), size));
		}

		std::string Utf8(const std::filesystem::path& path)
		{
			const auto value = path.u8string();
			return std::string(reinterpret_cast<const char*>(value.data()), value.size());
		}

		/*********************************************************************
		 \brief  Receives Mono's own log messages and forwards them to the engine logger.
		         Registered with mono_trace_set_log_handler in Initialize().
		 *********************************************************************/
		void MonoLog(const char* domain, const char* level, const char* message, mono_bool fatal, void*)
		{
			// Mono may log from its GC threads. Never allow a C++ exception across this C callback.
			try
			{
				const std::string_view severity = level ? level : "";
				if (fatal || severity == "error" || severity == "critical")
					CRU_ERROR("[Mono/{}] {}", domain ? domain : "runtime", message ? message : "");
				else if (severity == "warning")
					CRU_WARN("[Mono/{}] {}", domain ? domain : "runtime", message ? message : "");
				else
					CRU_INFO("[Mono/{}] {}", domain ? domain : "runtime", message ? message : "");
			}
			catch (...)
			{
			}
		}

		// ======================================================================
		// 2. Reflection and method lookup helpers
		// ======================================================================
		/*********************************************************************
		 \brief  Turns a thrown C# exception into readable text:
		         "Namespace.ExceptionType: message + stack trace".
		 *********************************************************************/
		std::string ManagedException(MonoObject* exception)
		{
			ManagedCallScope scope;
			GcRoot root(exception);
			auto* type = mono_object_get_class(root.Get());
			const std::string space = mono_class_get_namespace(type);
			const auto name = (space.empty() ? "" : space + ".") + mono_class_get_name(type);
			MonoObject* formattingException = nullptr;
			auto* message = mono_object_to_string(root.Get(), &formattingException);
			if (formattingException || !message)
				return name + " (exception formatting unavailable)";
			GcRoot messageRoot(reinterpret_cast<MonoObject*>(message));
			std::string text;
			if (!FromManagedString(reinterpret_cast<MonoString*>(messageRoot.Get()), text))
				return name + " (invalid UTF-16 diagnostic)";
			return text.starts_with(name) ? text : name + ": " + text;
		}

		/*********************************************************************
		 \brief  Calls a .NET reflection method (e.g. Type.GetMethods) by name on
		         `target`, catching any C# exception into `error`.
		 \param  count      number of arguments the method takes
		 \param  arguments  Mono-style argument pointers (may be nullptr)
		 \param  result     receives the (rooted) return value
		 *********************************************************************/
		// User metadata goes through checked managed reflection first. Several
		// legacy Mono native class/signature accessors assert on unresolved types.
		bool Reflect(MonoObject* target, const char* name, int count, void** arguments, GcRoot& result,
		             std::string& error)
		{
			GcRoot owner(target);
			MonoMethod* method = nullptr;
			for (auto* type = mono_object_get_class(owner.Get()); type && !method;
			     type = mono_class_get_parent(type))
				method = mono_class_get_method_from_name(type, name, count);
			if (!method)
			{
				error = std::string("Framework reflection method is unavailable: ") + name;
				return false;
			}
			ManagedCallScope scope;
			MonoObject* exception = nullptr;
			auto* value = mono_runtime_invoke(method, owner.Get(), arguments, &exception);
			if (exception)
			{
				error = ManagedException(exception);
				return false;
			}
			result = GcRoot(value);
			return true;
		}

		/*********************************************************************
		 \brief  Touches every public method, constructor, parameter, return type and
		         field of a class through reflection. If a type the class depends on
		         is missing (e.g. a DLL was not deployed), this fails with a C#
		         exception we can report, instead of Mono aborting the process later.
		 *********************************************************************/
		bool ValidateMembers(MonoObject* reflectedType, std::string& error)
		{
			GcRoot interfaces;
			if (!Reflect(reflectedType, "GetInterfaces", 0, nullptr, interfaces, error))
				return false;
			for (const char* group : {"GetMethods", "GetConstructors"})
			{
				GcRoot members;
				if (!Reflect(reflectedType, group, 0, nullptr, members, error) || !members.Get())
					return false;
				auto* array = reinterpret_cast<MonoArray*>(members.Get());
				for (uintptr_t i = 0; i < mono_array_length(array); ++i)
				{
					GcRoot member(mono_array_get(array, MonoObject*, i));
					GcRoot parameters;
					if (!Reflect(member.Get(), "GetParameters", 0, nullptr, parameters, error) ||
					    !parameters.Get())
						return false;
					auto* parameterArray = reinterpret_cast<MonoArray*>(parameters.Get());
					for (uintptr_t p = 0; p < mono_array_length(parameterArray); ++p)
					{
						GcRoot parameter(mono_array_get(parameterArray, MonoObject*, p));
						GcRoot parameterType;
						if (!Reflect(parameter.Get(), "get_ParameterType", 0, nullptr, parameterType, error))
							return false;
					}
					if (std::strcmp(group, "GetMethods") == 0)
					{
						GcRoot returnType;
						if (!Reflect(member.Get(), "get_ReturnType", 0, nullptr, returnType, error))
							return false;
					}
				}
			}
			// Resolve public field signatures through checked managed reflection
			// before native metadata access (missing dependencies can otherwise abort Mono).
			GcRoot fields;
			if (!Reflect(reflectedType, "GetFields", 0, nullptr, fields, error) || !fields.Get())
				return false;
			auto* fieldArray = reinterpret_cast<MonoArray*>(fields.Get());
			for (uintptr_t i = 0; i < mono_array_length(fieldArray); ++i)
			{
				GcRoot field(mono_array_get(fieldArray, MonoObject*, i)), fieldType;
				if (!Reflect(field.Get(), "get_FieldType", 0, nullptr, fieldType, error))
					return false;
			}
			return true;
		}

		/*********************************************************************
		 \brief  true if the class or method (identified by its metadata token) has
		         generic parameters, e.g. MyScript<T>. Those are not supported.
		 *********************************************************************/
		bool HasGenericParameters(MonoImage* image, uint32_t token, bool method)
		{
			// ECMA TypeOrMethodDef coded index: low bit selects method, remaining bits are RID.
			const uint32_t owner = ((token & 0x00ffffffu) << 1) | (method ? 1u : 0u);
			const auto* table = mono_image_get_table_info(image, MONO_TABLE_GENERICPARAM);
			for (int row = 0; row < mono_table_info_get_rows(table); ++row)
				if (mono_metadata_decode_row_col(table, row, MONO_GENERICPARAM_OWNER) == owner)
					return true;
			return false;
		}

		/*********************************************************************
		 \brief  true if C++ can use this class: public, top-level (not nested), a
		         class (not an interface or struct), and not generic.
		 *********************************************************************/
		bool SupportedClass(MonoClass* type)
		{
			const auto flags = mono_class_get_flags(type);
			return (flags & MONO_TYPE_ATTR_VISIBILITY_MASK) == MONO_TYPE_ATTR_PUBLIC &&
			       !(flags & MONO_TYPE_ATTR_INTERFACE) && !mono_class_get_nesting_type(type) &&
			       mono_type_get_type(mono_class_get_type(type)) == MONO_TYPE_CLASS &&
			       !mono_class_is_valuetype(type) &&
			       !HasGenericParameters(mono_class_get_image(type), mono_class_get_type_token(type), false);
		}

		/*********************************************************************
		 \brief  Returns the class's public, non-static, no-argument constructor,
		         or nullptr if it has none.
		 *********************************************************************/
		MonoMethod* DefaultConstructor(MonoClass* type)
		{
			void* iterator = nullptr;
			while (auto* method = mono_class_get_methods(type, &iterator))
			{
				const auto flags = mono_method_get_flags(method, nullptr);
				if (std::strcmp(mono_method_get_name(method), ".ctor") == 0 &&
				    (flags & MONO_METHOD_ATTR_ACCESS_MASK) == MONO_METHOD_ATTR_PUBLIC &&
				    !(flags & MONO_METHOD_ATTR_STATIC) &&
				    mono_signature_get_param_count(mono_method_signature(method)) == 0)
					return method;
			}
			return nullptr;
		}

		/*********************************************************************
		 \brief  The C# types the runtime can pass across the C++/C# boundary.
		 *********************************************************************/
		enum class ValueKind
		{
			Unsupported,
			Void,
			Boolean,
			Int32,
			Single,
			Double,
			String
		};

		/*********************************************************************
		 \brief  Maps a Mono type to a ValueKind (Unsupported for anything else,
		         including ref/out parameters).
		 *********************************************************************/
		ValueKind ManagedKind(MonoType* type)
		{
			if (!type || mono_type_is_byref(type))
				return ValueKind::Unsupported;
			switch (mono_type_get_type(type))
			{
			case MONO_TYPE_VOID:
				return ValueKind::Void;
			case MONO_TYPE_BOOLEAN:
				return ValueKind::Boolean;
			case MONO_TYPE_I4:
				return ValueKind::Int32;
			case MONO_TYPE_R4:
				return ValueKind::Single;
			case MONO_TYPE_R8:
				return ValueKind::Double;
			case MONO_TYPE_STRING:
				return ValueKind::String;
			default:
				return ValueKind::Unsupported;
			}
		}

		/*********************************************************************
		 \brief  true if a ScriptValue holds exactly the C++ type for `kind`
		         (no implicit conversions: an int will not match a float parameter).
		 *********************************************************************/
		bool Matches(ValueKind kind, const ScriptValue& value)
		{
			switch (kind)
			{
			case ValueKind::Boolean:
				return std::holds_alternative<bool>(value);
			case ValueKind::Int32:
				return std::holds_alternative<int32_t>(value);
			case ValueKind::Single:
				return std::holds_alternative<float>(value);
			case ValueKind::Double:
				return std::holds_alternative<double>(value);
			case ValueKind::String:
				return std::holds_alternative<std::string>(value) ||
				       std::holds_alternative<std::nullptr_t>(value);
			default:
				return false;
			}
		}

		/*********************************************************************
		 \brief  Finds a public method by name whose parameters exactly match
		         `arguments`. Searches the class first, then its base classes; the
		         nearest match wins. Fails if two overloads match equally.
		 *********************************************************************/
		MonoMethod* FindMethod(MonoClass* type, const std::string& name, bool isStatic,
		                       const std::vector<ScriptValue>& arguments, std::string& error)
		{
			if (name.empty() || name.front() == '.' || name.find('\0') != std::string::npos)
			{
				error = "Invalid method name (constructors use CreateObject)";
				return nullptr;
			}
			for (auto* current = type; current; current = mono_class_get_parent(current))
			{
				MonoMethod* found = nullptr;
				void* iterator = nullptr;
				while (auto* method = mono_class_get_methods(current, &iterator))
				{
					const auto flags = mono_method_get_flags(method, nullptr);
					if (name != mono_method_get_name(method) ||
					    (flags & MONO_METHOD_ATTR_ACCESS_MASK) != MONO_METHOD_ATTR_PUBLIC ||
					    bool(flags & MONO_METHOD_ATTR_STATIC) != isStatic ||
					    (flags & MONO_METHOD_ATTR_ABSTRACT) ||
					    HasGenericParameters(mono_class_get_image(current), mono_method_get_token(method),
					                         true))
						continue;
					auto* signature = mono_method_signature(method);
					if (!signature || mono_signature_get_call_conv(signature) != MONO_CALL_DEFAULT ||
					    mono_signature_get_param_count(signature) != arguments.size() ||
					    ManagedKind(mono_signature_get_return_type(signature)) == ValueKind::Unsupported)
						continue;
					void* parameter = nullptr;
					bool matches = true;
					for (const auto& argument : arguments)
						if (!Matches(ManagedKind(mono_signature_get_params(signature, &parameter)), argument))
						{
							matches = false;
							break;
						}
					if (!matches)
						continue;
					if (found)
					{
						error = "Ambiguous managed method overload: " + name;
						return nullptr;
					}
					found = method;
				}
				if (found)
					return found; // nearest declaration wins; object has this concrete type
			}
			error = "No public supported " + std::string(isStatic ? "static" : "instance") +
			        " overload matches exact argument types: " + name;
			return nullptr;
		}

		// ======================================================================
		// 3. CallManaged
		// ======================================================================
		/*********************************************************************
		 \brief  Calls a C# method: converts each ScriptValue into what Mono expects
		         (strings become rooted C# strings), runs mono_runtime_invoke, then
		         converts the return value back into `result`.
		 \param  object  the target instance, or nullptr for a static method
		 \return false if the C# code threw (message in `error`).
		 *********************************************************************/
		bool CallManaged(MonoDomain* domain, MonoMethod* method, MonoObject* object,
		                 const std::vector<ScriptValue>& arguments, ScriptValue& result, std::string& error)
		{
			ManagedCallScope scope;
			struct Argument
			{
				uint8_t boolean = 0;
				int32_t integer = 0;
				float single = 0;
				double real = 0;
				GcRoot text;
			};
			GcRoot target(object);
			std::vector<Argument> storage(arguments.size());
			std::vector<void*> parameters(arguments.size());
			// Root/pin every string before retaining argument pointers or entering managed code.
			for (size_t i = 0; i < arguments.size(); ++i)
			{
				auto& slot = storage[i];
				if (auto* text = std::get_if<std::string>(&arguments[i]))
				{
					std::wstring wide;
					if (!ToUtf16(*text, wide))
					{
						error = "String argument is not valid UTF-8 or is too long";
						return false;
					}
					auto* value = mono_string_new_utf16(
					    domain, reinterpret_cast<const mono_unichar2*>(wide.data()), int32_t(wide.size()));
					if (!value)
					{
						error = "Mono could not allocate a string argument";
						return false;
					}
					slot.text = GcRoot(reinterpret_cast<MonoObject*>(value));
				}
			}
			for (size_t i = 0; i < arguments.size(); ++i)
			{
				auto& slot = storage[i];
				const auto& value = arguments[i];
				if (auto* boolean = std::get_if<bool>(&value))
				{
					slot.boolean = *boolean ? 1 : 0;
					parameters[i] = &slot.boolean;
				}
				else if (auto* integer = std::get_if<int32_t>(&value))
				{
					slot.integer = *integer;
					parameters[i] = &slot.integer;
				}
				else if (auto* single = std::get_if<float>(&value))
				{
					slot.single = *single;
					parameters[i] = &slot.single;
				}
				else if (auto* real = std::get_if<double>(&value))
				{
					slot.real = *real;
					parameters[i] = &slot.real;
				}
				else
					parameters[i] = slot.text.Get(); // null String is passed as null
			}
			MonoObject* exception = nullptr;
			auto* returned = mono_runtime_invoke(method, target.Get(), parameters.data(), &exception);
			if (exception)
			{
				error = ManagedException(exception);
				return false;
			}
			GcRoot value(returned);
			const auto kind = ManagedKind(mono_signature_get_return_type(mono_method_signature(method)));
			if (kind == ValueKind::Void)
			{
				result = std::monostate{};
				return true;
			}
			if (kind == ValueKind::String)
			{
				if (!value.Get())
				{
					result = nullptr;
					return true;
				}
				std::string text;
				if (!FromManagedString(reinterpret_cast<MonoString*>(value.Get()), text))
				{
					error = "Managed return string contains invalid UTF-16";
					return false;
				}
				result = std::move(text);
				return true;
			}
			if (!value.Get())
			{
				error = "Managed value return was unexpectedly null";
				return false;
			}
			void* unboxed = mono_object_unbox(value.Get());
			switch (kind)
			{
			case ValueKind::Boolean:
				result = *static_cast<uint8_t*>(unboxed) != 0;
				break;
			case ValueKind::Int32:
				result = *static_cast<int32_t*>(unboxed);
				break;
			case ValueKind::Single:
				result = *static_cast<float*>(unboxed);
				break;
			case ValueKind::Double:
				result = *static_cast<double*>(unboxed);
				break;
			default:
				error = "Unsupported managed return type";
				return false;
			}
			return true;
		}

		// ======================================================================
		// 4. Public fields (Inspector values)
		// ======================================================================
		/*********************************************************************
		 \brief  One public field of a C# class and its (empty) saved value.
		 *********************************************************************/
		struct InspectableField
		{
			MonoClassField* field;
			ScriptFieldValue value;
		};

		/*********************************************************************
		 \brief  true if a field's type is the class Crucible.<name> from
		         ScriptCore (e.g. "Entity", "Prefab" - references assigned in the
		         Inspector). The assembly is checked too, so a user class with
		         the same name is not mistaken for it.
		 *********************************************************************/
		bool IsScriptCoreClass(MonoType* type, const char* name)
		{
			if (!type || mono_type_is_byref(type) || mono_type_get_type(type) != MONO_TYPE_CLASS)
				return false;
			MonoClass* klass = mono_class_from_mono_type(type);
			if (!klass || std::strcmp(mono_class_get_namespace(klass), "Crucible") != 0 ||
			    std::strcmp(mono_class_get_name(klass), name) != 0)
				return false;
			const char* image = mono_image_get_name(mono_class_get_image(klass));
			return image && std::strcmp(image, "Crucible.ScriptCore") == 0;
		}

		/*********************************************************************
		 \brief  true if `klass` is Crucible.ScriptableObject (ScriptCore) or
		         derives from it: a data asset class (Unity's ScriptableObject).
		 *********************************************************************/
		bool IsDataAssetClass(MonoClass* klass)
		{
			for (auto* current = klass; current; current = mono_class_get_parent(current))
				if (std::strcmp(mono_class_get_namespace(current), "Crucible") == 0 &&
				    std::strcmp(mono_class_get_name(current), "ScriptableObject") == 0)
				{
					const char* image = mono_image_get_name(mono_class_get_image(current));
					return image && std::strcmp(image, "Crucible.ScriptCore") == 0;
				}
			return false;
		}

		/*********************************************************************
		 \brief  A field type's class if it is a data asset class (see
		         IsDataAssetClass), else nullptr.
		 *********************************************************************/
		MonoClass* DataAssetClassOf(MonoType* type)
		{
			if (!type || mono_type_is_byref(type) || mono_type_get_type(type) != MONO_TYPE_CLASS)
				return nullptr;
			MonoClass* klass = mono_class_from_mono_type(type);
			return klass && IsDataAssetClass(klass) ? klass : nullptr;
		}

		/*********************************************************************
		 \brief  "Namespace.Class" (or "Class" with no namespace).
		 *********************************************************************/
		std::string FullClassName(MonoClass* klass)
		{
			const std::string space = mono_class_get_namespace(klass);
			return (space.empty() ? "" : space + ".") + mono_class_get_name(klass);
		}

		/*********************************************************************
		 \brief  A field type's class if it is an enum stored as an int (the C#
		         default), else nullptr. Other enum sizes are not inspectable.
		 *********************************************************************/
		MonoClass* IntEnumClassOf(MonoType* type)
		{
			if (!type || mono_type_is_byref(type) || mono_type_get_type(type) != MONO_TYPE_VALUETYPE)
				return nullptr;
			MonoClass* klass = mono_class_from_mono_type(type);
			if (!klass || !mono_class_is_enum(klass))
				return nullptr;
			MonoType* base = mono_class_enum_basetype(klass);
			return base && mono_type_get_type(base) == MONO_TYPE_I4 ? klass : nullptr;
		}

		/*********************************************************************
		 \brief  Reads `assetId` out of a managed asset reference
		         (Crucible.Prefab, AudioClip, Texture, Font, Material, Model).
		 *********************************************************************/
		uint64_t ReadAssetId(MonoObject* asset)
		{
			MonoClassField* id = mono_class_get_field_from_name(mono_object_get_class(asset), "assetId");
			uint64_t value = 0;
			if (id)
				mono_field_get_value(asset, id, &value);
			return value;
		}

		/*********************************************************************
		 \brief  Creates a managed asset reference (Prefab, AudioClip, Texture, Font, Material, Model) for an
		         asset guid, writing its `assetId` field directly (no
		         constructor runs).
		 *********************************************************************/
		MonoObject* NewManagedAsset(MonoDomain* domain, MonoClass* klass, uint64_t assetId)
		{
			MonoClassField* id = mono_class_get_field_from_name(klass, "assetId");
			if (!id)
				return nullptr;
			MonoObject* object = mono_object_new(domain, klass);
			if (object)
				mono_field_set_value(object, id, &assetId);
			return object;
		}

		/*********************************************************************
		 \brief  Reads (index, generation) out of a managed Crucible.Entity.
		         See Entity.cs: the fields are named `index` and `generation`.
		 *********************************************************************/
		bool ReadEntityIdentity(MonoObject* entity, Entity& out)
		{
			MonoClass* klass = mono_object_get_class(entity);
			MonoClassField* index = mono_class_get_field_from_name(klass, "index");
			MonoClassField* generation = mono_class_get_field_from_name(klass, "generation");
			if (!index || !generation)
				return false;
			uint32_t values[2] = {0, 0};
			mono_field_get_value(entity, index, &values[0]);
			mono_field_get_value(entity, generation, &values[1]);
			out = Entity{values[0], values[1]};
			return true;
		}

		/*********************************************************************
		 \brief  Creates a managed Crucible.Entity for a live entity. No
		         constructor runs: the two id fields are written directly
		         (Entity.cs keeps everything else lazily created).
		 \return The new object, or nullptr if Entity.cs lacks the fields.
		 *********************************************************************/
		MonoObject* NewManagedEntity(MonoDomain* domain, MonoClass* klass, Entity entity)
		{
			MonoClassField* index = mono_class_get_field_from_name(klass, "index");
			MonoClassField* generation = mono_class_get_field_from_name(klass, "generation");
			if (!index || !generation)
				return nullptr;
			MonoObject* object = mono_object_new(domain, klass);
			if (!object)
				return nullptr;
			uint32_t indexValue = entity.index, generationValue = entity.generation;
			mono_field_set_value(object, index, &indexValue);
			mono_field_set_value(object, generation, &generationValue);
			return object;
		}

		/*********************************************************************
		 \brief  If a field's type is one of the ScriptCore component wrappers
		         (kScriptComponentTypes, e.g. Crucible.Transform), returns its
		         name ("Transform"); otherwise nullptr.
		 *********************************************************************/
		const char* ScriptCoreComponentType(MonoType* type)
		{
			for (const char* name : kScriptComponentTypes)
				if (IsScriptCoreClass(type, name))
					return name;
			return nullptr;
		}

		/*********************************************************************
		 \brief  Reads which entity a managed component wrapper (Transform,
		         RigidBody, ...) belongs to: its private `entity` field, a
		         Crucible.EntityIdentity whose fields are `index` and
		         `generation` (EntityScript.cs - keep those names).
		 *********************************************************************/
		bool ReadComponentOwner(MonoObject* component, Entity& out)
		{
			MonoClassField* owner = mono_class_get_field_from_name(mono_object_get_class(component), "entity");
			if (!owner)
				return false;
			MonoType* ownerType = mono_field_get_type(owner);
			if (mono_type_get_type(ownerType) != MONO_TYPE_VALUETYPE)
				return false;
			MonoClass* identity = mono_class_from_mono_type(ownerType);
			MonoClassField* index = mono_class_get_field_from_name(identity, "index");
			MonoClassField* generation = mono_class_get_field_from_name(identity, "generation");
			uint32_t raw[2] = {0, 0};
			if (!index || !generation || mono_class_value_size(identity, nullptr) != sizeof(raw))
				return false;
			// Copy the struct out, then box it: a boxed struct's fields read like any
			// object's, so we never depend on its layout.
			mono_field_get_value(component, owner, raw);
			GcRoot boxed(mono_value_box(mono_object_get_domain(component), identity, raw));
			if (!boxed.Get())
				return false;
			uint32_t values[2] = {0, 0};
			mono_field_get_value(boxed.Get(), index, &values[0]);
			mono_field_get_value(boxed.Get(), generation, &values[1]);
			out = Entity{values[0], values[1]};
			return true;
		}

		/*********************************************************************
		 \brief  Creates the managed component wrapper of class `componentClass`
		         (e.g. Crucible.Transform) for a live entity, by calling
		         Entity.GetComponentOfType in C# - so the wrapper is built exactly
		         the way scripts get one.
		 \param  component  receives the wrapper, or stays null if the entity
		                    has no such component
		 \return false (and why) if the call itself failed.
		 *********************************************************************/
		bool NewManagedComponent(MonoDomain* domain, MonoClass* componentClass, Entity entity, GcRoot& component,
		                         std::string& error)
		{
			MonoClass* entityClass = mono_class_from_name(mono_class_get_image(componentClass), "Crucible", "Entity");
			MonoMethod* method = entityClass ? mono_class_get_method_from_name(entityClass, "GetComponentOfType", 1)
			                                 : nullptr;
			if (!method)
			{
				error = "Crucible.Entity.GetComponentOfType is missing from ScriptCore";
				return false;
			}
			GcRoot owner(NewManagedEntity(domain, entityClass, entity));
			GcRoot type(reinterpret_cast<MonoObject*>(mono_type_get_object(domain, mono_class_get_type(componentClass))));
			if (!owner.Get() || !type.Get())
			{
				error = "Could not create the entity reference";
				return false;
			}
			void* arguments[] = {type.Get()};
			ManagedCallScope scope;
			MonoObject* exception = nullptr;
			MonoObject* result = mono_runtime_invoke(method, owner.Get(), arguments, &exception);
			if (exception)
			{
				error = ManagedException(exception);
				return false;
			}
			component = GcRoot(result);
			return true;
		}

		/*********************************************************************
		 \brief  Lists and structs nest; this bounds how deep (a class holding a
		         field of its own type would otherwise go on forever). Each list
		         item and each group is one level: 12 leaves room for data such as
		         a list of groups whose items hold polymorphic groups with lists.
		 *********************************************************************/
		constexpr int MaxFieldDepth = 12;

		/*********************************************************************
		 \brief  true for a [Serializable] class or struct whose public fields the
		         Inspector can show as a group (ScriptFieldType::Struct), and for
		         ScriptCore's Vector2 / Vector3 / Color. An abstract [Serializable]
		         class is a polymorphic group: its value is one of its subclasses,
		         named in ScriptFieldValue::text. Not for scripts, data assets,
		         generics or (non-abstract) classes with no public no-argument
		         constructor (they could not be made).
		 *********************************************************************/
		MonoClass* SerializableClassOf(MonoType* type)
		{
			if (!type || mono_type_is_byref(type))
				return nullptr;
			const int kind = mono_type_get_type(type);
			if (kind != MONO_TYPE_CLASS && kind != MONO_TYPE_VALUETYPE)
				return nullptr;
			MonoClass* klass = mono_class_from_mono_type(type);
			if (!klass || mono_class_is_enum(klass))
				return nullptr;
			const char* owner = mono_image_get_name(mono_class_get_image(klass));
			if (owner && std::strcmp(owner, "Crucible.ScriptCore") == 0 &&
			    std::strcmp(mono_class_get_namespace(klass), "Crucible") == 0)
			{
				const char* name = mono_class_get_name(klass);
				if (std::strcmp(name, "Vector2") == 0 || std::strcmp(name, "Vector3") == 0 || std::strcmp(name, "Color") == 0)
					return klass;   // engine value types edited field by field (X, Y, Z / R, G, B, A)
				if (std::strcmp(name, "Curve") == 0)
					return klass;   // Crucible.Curve: its points and settings, drawn as a graph by the Editor
			}
			const auto flags = mono_class_get_flags(klass);
			if (!(flags & MONO_TYPE_ATTR_SERIALIZABLE) ||
			    HasGenericParameters(mono_class_get_image(klass), mono_class_get_type_token(klass), false))
				return nullptr;
			const char* image = mono_image_get_name(mono_class_get_image(klass));
			if (!image || std::strcmp(image, "mscorlib") == 0 || std::strcmp(image, "Crucible.ScriptCore") == 0)
				return nullptr;   // framework and engine types are not field groups
			if (IsDataAssetClass(klass))
				return nullptr;
			for (auto* current = klass; current; current = mono_class_get_parent(current))
				if (std::strcmp(mono_class_get_name(current), "EntityScript") == 0 &&
				    std::strcmp(mono_class_get_namespace(current), "Crucible") == 0)
					return nullptr;
			// An abstract class is a group whose value is one of its subclasses (the concrete class is
			// saved in ScriptFieldValue::text): it is never made itself, so it needs no constructor.
			if (!mono_class_is_valuetype(klass) && !(flags & MONO_TYPE_ATTR_ABSTRACT) && !DefaultConstructor(klass))
				return nullptr;
			return klass;
		}

		/*********************************************************************
		 \brief  A class by "Namespace.Class", in any assembly loaded in the
		         domain (the scripts, ScriptCore), or nullptr.
		 *********************************************************************/
		MonoClass* FindLoadedClass(const std::string& fullName)
		{
			struct Search { std::string nameSpace, name; MonoClass* found = nullptr; } search;
			const auto dot = fullName.rfind('.');
			search.nameSpace = dot == std::string::npos ? std::string() : fullName.substr(0, dot);
			search.name = dot == std::string::npos ? fullName : fullName.substr(dot + 1);
			mono_assembly_foreach([](void* assembly, void* user) {
				auto* s = static_cast<Search*>(user);
				if (s->found || !assembly)
					return;
				if (MonoImage* image = mono_assembly_get_image(static_cast<MonoAssembly*>(assembly)))
					s->found = mono_class_from_name(image, s->nameSpace.c_str(), s->name.c_str());
			}, &search);
			return search.found;
		}

		/*********************************************************************
		 \brief  The class a group value is written as: `declared` (the field's
		         or list's type), or the subclass named by `concrete` (a
		         polymorphic group's ScriptFieldValue::text). nullptr when the
		         name is not a usable subclass of `declared`, or when
		         `declared` is abstract and no subclass is named.
		 *********************************************************************/
		MonoClass* GroupClassFor(MonoClass* declared, const std::string& concrete)
		{
			if (!declared)
				return nullptr;
			const bool isAbstract = (mono_class_get_flags(declared) & MONO_TYPE_ATTR_ABSTRACT) != 0;
			if (concrete.empty() || concrete == FullClassName(declared))
				return isAbstract ? nullptr : declared;
			MonoClass* found = FindLoadedClass(concrete);
			if (!found || found == declared || !mono_class_is_subclass_of(found, declared, false) ||
			    (mono_class_get_flags(found) & MONO_TYPE_ATTR_ABSTRACT) || !DefaultConstructor(found))
				return nullptr;
			return found;
		}

		/*********************************************************************
		 \brief  Sets value.type (and componentType) for a C# type the Inspector
		         can show. false for any other type. A List's componentType is
		         its element's tag (ScriptElementTag); lists of lists are not
		         supported.
		 *********************************************************************/
		bool DescribeType(MonoType* fieldType, ScriptFieldValue& value)
		{
			value.componentType.clear();
			if (IsScriptCoreClass(fieldType, "Entity"))
				value.type = ScriptFieldType::Entity;
			else if (IsScriptCoreClass(fieldType, "Prefab"))
				value.type = ScriptFieldType::Prefab;
			else if (IsScriptCoreClass(fieldType, "AudioClip"))
				value.type = ScriptFieldType::AudioClip;
			else if (IsScriptCoreClass(fieldType, "Texture"))
				value.type = ScriptFieldType::Texture;
			else if (IsScriptCoreClass(fieldType, "Font"))
				value.type = ScriptFieldType::Font;
			else if (IsScriptCoreClass(fieldType, "Material"))
				value.type = ScriptFieldType::Material;
			else if (IsScriptCoreClass(fieldType, "Model"))
				value.type = ScriptFieldType::Model;
			else if (IsScriptCoreClass(fieldType, "StateGraph"))
				value.type = ScriptFieldType::StateGraph;
			else if (MonoClass* dataClass = DataAssetClassOf(fieldType))
			{
				value.type = ScriptFieldType::DataAsset;
				value.componentType = FullClassName(dataClass); // which data assets the picker offers
			}
			else if (MonoClass* enumClass = IntEnumClassOf(fieldType))
			{
				value.type = ScriptFieldType::Enum;
				value.componentType = FullClassName(enumClass); // its names: GetEnumValues
			}
			else if (IsScriptCoreClass(fieldType, "InputActionReference"))
				value.type = ScriptFieldType::InputAction;
			else if (const char* component = ScriptCoreComponentType(fieldType))
			{
				value.type = ScriptFieldType::Component;
				value.componentType = component;
			}
			else if (fieldType && !mono_type_is_byref(fieldType) && mono_type_get_type(fieldType) == MONO_TYPE_SZARRAY)
			{
				MonoClass* elementClass = mono_class_get_element_class(mono_class_from_mono_type(fieldType));
				ScriptFieldValue element;
				if (!elementClass || !DescribeType(mono_class_get_type(elementClass), element) ||
				    element.type == ScriptFieldType::List)
					return false;
				value.type = ScriptFieldType::List;
				value.componentType = ScriptElementTag(element.type, element.componentType);
			}
			else if (MonoClass* group = SerializableClassOf(fieldType))
			{
				value.type = ScriptFieldType::Struct;
				value.componentType = FullClassName(group);
			}
			else switch (ManagedKind(fieldType))
			{
			case ValueKind::Boolean:
				value.type = ScriptFieldType::Boolean;
				break;
			case ValueKind::Int32:
				value.type = ScriptFieldType::Int32;
				break;
			case ValueKind::Single:
				value.type = ScriptFieldType::Single;
				break;
			case ValueKind::Double:
				value.type = ScriptFieldType::Double;
				break;
			case ValueKind::String:
				value.type = ScriptFieldType::String;
				break;
			default:
				return false;
			}
			return true;
		}

		/*********************************************************************
		 \brief  Lists the fields the Inspector can show: public, non-static, not
		         readonly/const, not [NonSerialized], of a type DescribeType knows
		         (bool/int/float/double/string, entity and component references,
		         asset references, data assets, enums, input actions, arrays of
		         those, and [Serializable] classes and structs). Includes fields
		         inherited from base classes.
		 *********************************************************************/
		std::vector<InspectableField> InspectableFields(MonoClass* type)
		{
			std::vector<InspectableField> result;
			for (auto* owner = type; owner; owner = mono_class_get_parent(owner))
			{
				void* iterator = nullptr;
				while (auto* field = mono_class_get_fields(owner, &iterator))
				{
					const auto flags = mono_field_get_flags(field);
					if ((flags & MONO_FIELD_ATTR_FIELD_ACCESS_MASK) != MONO_FIELD_ATTR_PUBLIC ||
					    flags & (MONO_FIELD_ATTR_STATIC | MONO_FIELD_ATTR_INIT_ONLY |
					             MONO_FIELD_ATTR_LITERAL | MONO_FIELD_ATTR_NOT_SERIALIZED))
						continue;
					ScriptFieldValue value;
					if (!DescribeType(mono_field_get_type(field), value))
						continue;
					const std::string space = mono_class_get_namespace(owner);
					value.declaringType = (space.empty() ? "" : space + ".") + mono_class_get_name(owner);
					value.name = mono_field_get_name(field);
					result.push_back({field, std::move(value)});
				}
			}
			return result;
		}

		/*********************************************************************
		 \brief  Where one value lives: a field of an object, or one element of
		         an array. Reading and writing go through it, so a list's items
		         use the same code as a script's fields.
		 *********************************************************************/
		struct ValueSlot
		{
			MonoObject* owner = nullptr;      // a field of this object...
			MonoClassField* field = nullptr;
			MonoArray* array = nullptr;       // ...or this array's element
			uintptr_t index = 0;
			MonoType* type = nullptr;         // the C# type stored there

			void* ElementAddress() const
			{
				const int size = mono_array_element_size(mono_object_get_class(reinterpret_cast<MonoObject*>(array)));
				return mono_array_addr_with_size(array, size, index);
			}
			// Copies a value-type (bool, int, float, double) out of the slot.
			void GetRaw(void* out, size_t size) const
			{
				if (array)
					std::memcpy(out, ElementAddress(), size);
				else
					mono_field_get_value(owner, field, out);
			}
			void SetRaw(const void* data, size_t size) const
			{
				if (array)
					std::memcpy(ElementAddress(), data, size);
				else
					mono_field_set_value(owner, field, const_cast<void*>(data));
			}
			MonoObject* GetReference() const
			{
				if (array)
					return mono_array_get(array, MonoObject*, index);
				MonoObject* value = nullptr;
				mono_field_get_value(owner, field, &value);
				return value;
			}
			void SetReference(MonoObject* value) const
			{
				if (array)
					mono_array_setref(array, index, value);
				else
					mono_field_set_value(owner, field, value);
			}
		};

		std::string Join(const std::string& path, const std::string& name)
		{
			return path.empty() ? name : path + (name.empty() || name[0] == '[' ? "" : ".") + name;
		}

		bool ReadFieldsDeep(MonoDomain* domain, MonoObject* object, MonoClass* type, std::vector<ScriptFieldValue>& fields,
		                    int depth, const std::string& path, std::string& error);

		/*********************************************************************
		 \brief  Reads the value in a slot into \`value\` (whose type DescribeType
		         has set).
		 *********************************************************************/
		bool ReadValue(MonoDomain* domain, const ValueSlot& slot, ScriptFieldValue& value, int depth,
		               const std::string& path, std::string& error)
		{
			switch (value.type)
			{
			case ScriptFieldType::Boolean:
			{
				uint8_t flag = 0;
				slot.GetRaw(&flag, sizeof(flag));
				value.boolean = flag != 0;
				break;
			}
			case ScriptFieldType::Int32:
			case ScriptFieldType::Enum: // an int underneath
				slot.GetRaw(&value.integer, sizeof(value.integer));
				break;
			case ScriptFieldType::Single:
				slot.GetRaw(&value.single, sizeof(value.single));
				break;
			case ScriptFieldType::Double:
				slot.GetRaw(&value.real, sizeof(value.real));
				break;
			case ScriptFieldType::String:
			{
				GcRoot text(slot.GetReference());
				value.stringIsNull = !text.Get();
				if (text.Get() && !FromManagedString(reinterpret_cast<MonoString*>(text.Get()), value.text))
				{
					error = "Public field contains invalid UTF-16: " + path;
					return false;
				}
				break;
			}
			case ScriptFieldType::Entity:
			{
				// Shown as the target's scene id. An entity with no id (spawned
				// during Play) or a destroyed one reads as 0 ("None").
				GcRoot target(slot.GetReference());
				Entity entity;
				value.entityId = target.Get() && ReadEntityIdentity(target.Get(), entity)
				                     ? ScriptBindings::EntityContext::SceneIdOf(entity)
				                     : 0;
				break;
			}
			case ScriptFieldType::Component:
			{
				// Shown as the owning entity's scene id, like an Entity field.
				GcRoot component(slot.GetReference());
				Entity entity;
				value.entityId = component.Get() && ReadComponentOwner(component.Get(), entity)
				                     ? ScriptBindings::EntityContext::SceneIdOf(entity)
				                     : 0;
				break;
			}
			case ScriptFieldType::Prefab:
			case ScriptFieldType::AudioClip:
			case ScriptFieldType::Texture:
			case ScriptFieldType::Font:
			case ScriptFieldType::Material:
			case ScriptFieldType::Model:
			case ScriptFieldType::StateGraph:
			case ScriptFieldType::DataAsset:   // ScriptableObject keeps its guid in `assetId` too
			case ScriptFieldType::InputAction: // its `assetId` holds the action's id
			{
				GcRoot asset(slot.GetReference());
				value.assetId = asset.Get() ? ReadAssetId(asset.Get()) : 0;
				break;
			}
			case ScriptFieldType::List:
			{
				value.elements.clear();
				GcRoot array(slot.GetReference());   // null array = an empty list
				if (!array.Get() || depth >= MaxFieldDepth)
					break;
				auto* items = reinterpret_cast<MonoArray*>(array.Get());
				MonoClass* elementClass = mono_class_get_element_class(mono_object_get_class(array.Get()));
				ScriptFieldValue schema;
				if (!DescribeType(mono_class_get_type(elementClass), schema))
					break;
				for (uintptr_t i = 0; i < mono_array_length(items); ++i)
				{
					ScriptFieldValue item = schema;
					ValueSlot element;
					element.array = items;
					element.index = i;
					element.type = mono_class_get_type(elementClass);
					if (!ReadValue(domain, element, item, depth + 1, path + "[" + std::to_string(i) + "]", error))
						return false;
					value.elements.push_back(std::move(item));
				}
				break;
			}
			case ScriptFieldType::Struct:
			{
				value.elements.clear();
				MonoClass* klass = mono_class_from_mono_type(slot.type);
				if (!klass || depth >= MaxFieldDepth)
					break;
				GcRoot group;
				if (mono_class_is_valuetype(klass))   // a copy, boxed, to read its fields like an object's
					group = GcRoot(slot.array ? mono_value_box(domain, klass, slot.ElementAddress())
					                          : mono_field_get_value_object(domain, slot.field, slot.owner));
				else
					group = GcRoot(slot.GetReference());   // null class = its fields at their defaults
				value.text.clear();
				if (group.Get() && !mono_class_is_valuetype(klass))
				{
					// A polymorphic group (an abstract class, or a subclass held by a base-class field):
					// its fields are the object's own class's, and that class is saved by name.
					MonoClass* actual = mono_object_get_class(group.Get());
					if (actual && actual != klass)
					{
						value.text = FullClassName(actual);
						klass = actual;
					}
				}
				if (group.Get() && !ReadFieldsDeep(domain, group.Get(), klass, value.elements, depth + 1, path, error))
					return false;
				break;
			}
			}
			return true;
		}

		bool ReadFieldsDeep(MonoDomain* domain, MonoObject* object, MonoClass* type, std::vector<ScriptFieldValue>& fields,
		                    int depth, const std::string& path, std::string& error)
		{
			GcRoot owner(object);
			std::vector<ScriptFieldValue> result;
			for (auto entry : InspectableFields(type))
			{
				ValueSlot slot;
				slot.owner = owner.Get();
				slot.field = entry.field;
				slot.type = mono_field_get_type(entry.field);
				if (!ReadValue(domain, slot, entry.value, depth, Join(path, entry.value.name), error))
					return false;
				result.push_back(std::move(entry.value));
			}
			fields = std::move(result);
			return true;
		}

		/*********************************************************************
		 \brief  Reads the current value of every inspectable field from a C# object.
		 *********************************************************************/
		bool ReadFields(MonoObject* object, MonoClass* type, std::vector<ScriptFieldValue>& fields,
		                std::string& error)
		{
			return ReadFieldsDeep(mono_object_get_domain(object), object, type, fields, 0, "", error);
		}

		MonoObject* LoadDataAsset(MonoDomain* domain, MonoClass* wanted, uint64_t assetId, std::string& failure);

		/*********************************************************************
		 \brief  Checks saved values before anything is written: finite numbers,
		         valid UTF-8, all the way into lists and structs.
		 *********************************************************************/
		bool ValidateValue(const ScriptFieldValue& value, const std::string& path, std::string& error, int depth = 0)
		{
			if ((value.type == ScriptFieldType::Single && !std::isfinite(value.single)) ||
			    (value.type == ScriptFieldType::Double && !std::isfinite(value.real)))
			{
				error = "Public field requires a finite number: " + path;
				return false;
			}
			if (value.type == ScriptFieldType::String && !value.stringIsNull)
			{
				std::wstring wide;
				if (!ToUtf16(value.text, wide))
				{
					error = "Public field is not valid UTF-8: " + path;
					return false;
				}
			}
			if ((value.type == ScriptFieldType::List || value.type == ScriptFieldType::Struct) && depth < MaxFieldDepth)
				for (std::size_t i = 0; i < value.elements.size(); ++i)
				{
					const auto& item = value.elements[i];
					const std::string at = value.type == ScriptFieldType::List ? path + "[" + std::to_string(i) + "]"
					                                                           : Join(path, item.name);
					if (!ValidateValue(item, at, error, depth + 1))
						return false;
				}
			return true;
		}

		bool WriteFieldsDeep(MonoDomain* domain, MonoObject* object, MonoClass* type,
		                     const std::vector<ScriptFieldValue>& fields, int depth, const std::string& path,
		                     std::string& error);

		/*********************************************************************
		 \brief  Writes one saved value into a slot (a field or an array element).
		         References that cannot be resolved (a missing entity or asset)
		         become null with a warning: a bad reference never stops a script.
		 *********************************************************************/
		bool WriteValue(MonoDomain* domain, const ValueSlot& slot, const ScriptFieldValue& value, int depth,
		                const std::string& path, std::string& error)
		{
			MonoClass* klass = mono_class_from_mono_type(slot.type);
			switch (value.type)
			{
			case ScriptFieldType::Boolean:
			{
				uint8_t flag = value.boolean ? 1 : 0;
				slot.SetRaw(&flag, sizeof(flag));
				break;
			}
			case ScriptFieldType::Int32:
			case ScriptFieldType::Enum: // any int is stored, as C# allows; the Inspector offers the names
				slot.SetRaw(&value.integer, sizeof(value.integer));
				break;
			case ScriptFieldType::Single:
				slot.SetRaw(&value.single, sizeof(value.single));
				break;
			case ScriptFieldType::Double:
				slot.SetRaw(&value.real, sizeof(value.real));
				break;
			case ScriptFieldType::String:
			{
				std::wstring wide;
				ToUtf16(value.text, wide);
				GcRoot text(value.stringIsNull
				                ? nullptr
				                : reinterpret_cast<MonoObject*>(mono_string_new_utf16(
				                      domain, reinterpret_cast<const mono_unichar2*>(wide.data()),
				                      static_cast<int32_t>(wide.size()))));
				slot.SetReference(text.Get());
				break;
			}
			case ScriptFieldType::Entity:
			{
				// Scene id -> live entity -> new managed Entity. Unassigned or
				// missing targets become null, so scripts can test `!= null`.
				Entity entity;
				GcRoot target;
				if (value.entityId != 0)
				{
					if (ScriptBindings::EntityContext::FromSceneId(value.entityId, entity))
						target = GcRoot(NewManagedEntity(domain, klass, entity));
					else
						CRU_USER_WARN("[Script] Field '{}' points to an entity that is not in this scene; it will be null",
						              path);
				}
				slot.SetReference(target.Get());
				break;
			}
			case ScriptFieldType::Component:
			{
				// Scene id -> live entity -> its wrapper (Entity.GetComponentOfType).
				Entity entity;
				GcRoot component;
				if (value.entityId != 0)
				{
					if (!ScriptBindings::EntityContext::FromSceneId(value.entityId, entity))
						CRU_USER_WARN("[Script] Field '{}' points to an entity that is not in this scene; it will be null",
						              path);
					else
					{
						std::string failure;
						if (!NewManagedComponent(domain, klass, entity, component, failure))
							CRU_USER_WARN("[Script] Field '{}': {}; it will be null", path, failure);
						else if (!component.Get())
							CRU_USER_WARN("[Script] Field '{}' points to an entity with no {}; it will be null", path,
							              value.componentType);
					}
				}
				slot.SetReference(component.Get());
				break;
			}
			case ScriptFieldType::Prefab:
			case ScriptFieldType::AudioClip:
			case ScriptFieldType::Texture:
			case ScriptFieldType::Font:
			case ScriptFieldType::Material:
			case ScriptFieldType::Model:
			case ScriptFieldType::StateGraph:
			{
				// Asset guid -> new managed Prefab / AudioClip / Texture / Font / Material / Model / StateGraph;
				// unassigned or missing -> null.
				namespace Ctx = ScriptBindings::EntityContext;
				const bool exists = value.type == ScriptFieldType::Prefab    ? Ctx::IsPrefabAsset(value.assetId)
				                    : value.type == ScriptFieldType::AudioClip ? Ctx::IsAudioAsset(value.assetId)
				                    : value.type == ScriptFieldType::Texture   ? Ctx::IsTextureAsset(value.assetId)
				                    : value.type == ScriptFieldType::Material  ? Ctx::IsMaterialAsset(value.assetId)
				                    : value.type == ScriptFieldType::Model     ? Ctx::IsModelAsset(value.assetId)
				                    : value.type == ScriptFieldType::StateGraph ? Ctx::IsStateGraphAsset(value.assetId)
				                                                               : Ctx::IsFontAsset(value.assetId);
				const char* kind = value.type == ScriptFieldType::Prefab      ? "a prefab"
				                   : value.type == ScriptFieldType::AudioClip ? "an audio clip"
				                   : value.type == ScriptFieldType::Texture   ? "a texture"
				                   : value.type == ScriptFieldType::Material  ? "a material"
				                   : value.type == ScriptFieldType::Model     ? "a model"
				                   : value.type == ScriptFieldType::StateGraph ? "a state graph"
				                                                              : "a font";
				GcRoot asset;
				if (value.assetId != 0)
				{
					if (exists)
						asset = GcRoot(NewManagedAsset(domain, klass, value.assetId));
					else
						CRU_USER_WARN("[Script] Field '{}' points to {} that no longer exists; it will be null", path, kind);
				}
				slot.SetReference(asset.Get());
				break;
			}
			case ScriptFieldType::DataAsset:
			{
				// Asset guid -> the one shared object for that .asset file (LoadDataAsset);
				// unassigned, missing or the wrong class -> null, with a warning.
				GcRoot asset;
				if (value.assetId != 0)
				{
					std::string failure;
					if (MonoObject* loaded = LoadDataAsset(domain, klass, value.assetId, failure))
						asset = GcRoot(loaded);
					else
						CRU_USER_WARN("[Script] Field '{}': {}; it will be null", path, failure);
				}
				slot.SetReference(asset.Get());
				break;
			}
			case ScriptFieldType::InputAction:
			{
				// Action id -> new managed InputActionReference; unassigned -> null. A deleted
				// action still gets the object (unlike a deleted asset): the script then reads
				// an invalid action, which is never pressed and says which id in the log, and
				// the Inspector keeps showing "(missing)" so someone can pick a new one.
				GcRoot reference;
				if (value.assetId != 0)
				{
					if (InputActions::GetAsset() && InputActions::GetPathById(value.assetId).empty())
						CRU_USER_WARN("[Script] Field '{}' points to an input action (id {}) that is not in "
						              "Game.inputactions any more; it will never be pressed",
						              path, BindingIdToString(value.assetId));
					reference = GcRoot(NewManagedAsset(domain, klass, value.assetId));
				}
				slot.SetReference(reference.Get());
				break;
			}
			case ScriptFieldType::List:
			{
				// A new array of the saved items. An item whose saved type no longer matches the
				// element type (the C# changed) keeps the element's default.
				if (depth >= MaxFieldDepth)
					break;
				MonoClass* elementClass = mono_class_get_element_class(klass);
				ScriptFieldValue schema;
				if (!elementClass || !DescribeType(mono_class_get_type(elementClass), schema))
					break;
				GcRoot array(reinterpret_cast<MonoObject*>(mono_array_new(domain, elementClass, value.elements.size())));
				if (!array.Get())
				{
					error = "Could not create the array for " + path;
					return false;
				}
				for (std::size_t i = 0; i < value.elements.size(); ++i)
				{
					const ScriptFieldValue& item = value.elements[i];
					if (item.type != schema.type || item.componentType != schema.componentType)
						continue;
					ValueSlot element;
					element.array = reinterpret_cast<MonoArray*>(array.Get());
					element.index = i;
					element.type = mono_class_get_type(elementClass);
					if (!WriteValue(domain, element, item, depth + 1, path + "[" + std::to_string(i) + "]", error))
						return false;
				}
				slot.SetReference(array.Get());
				break;
			}
			case ScriptFieldType::Struct:
			{
				// The saved fields written into the group: a struct starts from zero (C# has no
				// field initializers for structs); a class keeps the object the field already
				// holds (its initializers), or gets a new one.
				if (!klass || depth >= MaxFieldDepth)
					break;
				if (mono_class_is_valuetype(klass))
				{
					GcRoot box(mono_object_new(domain, klass));
					if (!box.Get() || !WriteFieldsDeep(domain, box.Get(), klass, value.elements, depth + 1, path, error))
						return false;
					if (slot.array)
						mono_value_copy(slot.ElementAddress(), mono_object_unbox(box.Get()), klass);
					else
						mono_field_set_value(slot.owner, slot.field, mono_object_unbox(box.Get()));
					break;
				}
				// A polymorphic group: the class it was saved as (ScriptFieldValue::text). An abstract
				// field with no class picked (or a class that no longer exists) holds nothing.
				MonoClass* declared = klass;
				klass = GroupClassFor(declared, value.text);
				if (!klass)
				{
					if (!value.text.empty())
						CRU_USER_WARN("[Script] {}: '{}' is not a {} any more - left empty", path, value.text, FullClassName(declared));
					slot.SetReference(nullptr);
					break;
				}
				GcRoot group(slot.array ? nullptr : slot.GetReference());
				if (group.Get() && mono_object_get_class(group.Get()) != klass)
					group = GcRoot(nullptr);   // it holds another class: replaced by the saved one
				if (!group.Get())
				{
					MonoMethod* constructor = DefaultConstructor(klass);
					group = GcRoot(mono_object_new(domain, klass));
					if (!group.Get() || !constructor)
					{
						error = "Could not create a " + FullClassName(klass) + " for " + path;
						return false;
					}
					ManagedCallScope scope;
					MonoObject* exception = nullptr;
					mono_runtime_invoke(constructor, group.Get(), nullptr, &exception);
					if (exception)
					{
						error = FullClassName(klass) + " constructor threw: " + ManagedException(exception);
						return false;
					}
				}
				if (!WriteFieldsDeep(domain, group.Get(), klass, value.elements, depth + 1, path, error))
					return false;
				slot.SetReference(group.Get());
				break;
			}
			}
			return true;
		}

		bool WriteFieldsDeep(MonoDomain* domain, MonoObject* object, MonoClass* type,
		                     const std::vector<ScriptFieldValue>& fields, int depth, const std::string& path,
		                     std::string& error)
		{
			const auto schema = InspectableFields(type);
			std::vector<std::pair<const InspectableField*, const ScriptFieldValue*>> writes;
			// Validate the entire batch first. Obsolete/renamed/type-changed overrides
			// remain serialized but cannot write a different field after recompilation.
			for (const auto& value : fields)
			{
				const auto found = std::find_if(schema.begin(), schema.end(),
				                                [&](const auto& entry)
				                                {
					                                return SameScriptField(entry.value, value);
				                                });
				if (found == schema.end())
					continue;
				if (!ValidateValue(value, Join(path, value.name), error))
					return false;
				writes.emplace_back(&*found, &value);
			}
			GcRoot owner(object);
			for (const auto& [entry, input] : writes)
			{
				ValueSlot slot;
				slot.owner = owner.Get();
				slot.field = entry->field;
				slot.type = mono_field_get_type(entry->field);
				if (!WriteValue(domain, slot, *input, depth, Join(path, input->name), error))
					return false;
			}
			return true;
		}

		/*********************************************************************
		 \brief  Writes saved field values into a C# object. All values are validated
		         first (finite numbers, valid UTF-8); if any is invalid nothing is
		         written. Values for fields that no longer exist are skipped.
		 *********************************************************************/
		bool WriteFields(MonoDomain* domain, MonoObject* object, MonoClass* type,
		                 const std::vector<ScriptFieldValue>& fields, std::string& error)
		{
			return WriteFieldsDeep(domain, object, type, fields, 0, "", error);
		}

		// ======================================================================
		// 4b. Data assets (.asset): Unity's ScriptableObject
		// ======================================================================
		// One shared C# object per .asset file, made the first time a field or
		// ScriptableObject.Load asks for it and kept until the file changes, Play
		// starts or stops (ScriptRuntime::ClearDataAssets), or scripts reload.

		/*********************************************************************
		 \brief  A loaded data asset: a strong GC handle to its object and the
		         file time it was read at (a newer file is read again).
		 *********************************************************************/
		struct CachedDataAsset
		{
			uint32_t handle = 0;
			std::filesystem::file_time_type writeTime{};
		};

		// Asset guid -> loaded object (main thread only, like every script call).
		std::map<uint64_t, CachedDataAsset>& DataAssetCache()
		{
			static std::map<uint64_t, CachedDataAsset> cache;
			return cache;
		}

		// Guids being loaded right now: a data asset that (through its fields) refers
		// back to itself gets null there instead of loading forever.
		std::set<uint64_t>& DataAssetsLoading()
		{
			static std::set<uint64_t> loading;
			return loading;
		}

		/*********************************************************************
		 \brief  Drops every loaded data asset (their GC handles). The objects
		         live on while scripts still reference them; the next request
		         reads the file again.
		 *********************************************************************/
		// Bumped by every ForgetDataAssets: C# ScriptableObject.Generation, so a script's lookup
		// table (part id -> PartData) knows to rebuild with the newly loaded objects.
		int32_t& DataAssetGeneration()
		{
			static int32_t generation = 1;
			return generation;
		}

		void ForgetDataAssets()
		{
			++DataAssetGeneration();
			for (const auto& [id, cached] : DataAssetCache())
			{
				(void)id;
				if (cached.handle)
					mono_gchandle_free(cached.handle);
			}
			DataAssetCache().clear();
		}

		/*********************************************************************
		 \brief  Reads a .asset file into a DataAssetFile. false (and why) if it
		         is missing, too big or not valid JSON.
		 *********************************************************************/
		bool ReadDataAssetFile(const AssetEntry& entry, DataAssetFile& file, std::string& failure)
		{
			AssetManager* assets = ScriptBindings::EntityContext::GetAssets();
			constexpr std::uintmax_t MaxBytes = 4u * 1024u * 1024u;
			std::string text;
			if (!assets || entry.sizeBytes > MaxBytes || !assets->ReadText(entry.virtualPath, text))
			{
				failure = "could not read data asset '" + entry.virtualPath + "'";
				return false;
			}
			file = DataAssetFile{};
			if (!Reflection::FromJson(text, file) || file.className.empty())
			{
				failure = "data asset '" + entry.virtualPath + "' is not valid (needs \"namespace\", \"class\", \"fields\")";
				return false;
			}
			return true;
		}

		/*********************************************************************
		 \brief  The shared object for a data asset, loading it if needed.
		 \param  wanted  the class the caller needs (the field's type): the file's
		                 class must be it or derive from it. The file's class is
		                 looked up in the same DLL as `wanted`.
		 \return the object (kept alive by the cache), or nullptr and why.
		 *********************************************************************/
		MonoObject* LoadDataAsset(MonoDomain* domain, MonoClass* wanted, uint64_t assetId, std::string& failure)
		{
			AssetManager* assets = ScriptBindings::EntityContext::GetAssets();
			const AssetEntry* entry = assets && assetId ? assets->FindByGuid(xresource::instance_guid{assetId}) : nullptr;
			if (!entry || entry->type != AssetType::DataAsset || !wanted)
			{
				failure = "it points to a data asset that no longer exists";
				return nullptr;
			}
			std::error_code ec;
			const auto writeTime = std::filesystem::last_write_time(entry->absolutePath, ec);
			auto& cache = DataAssetCache();
			if (const auto found = cache.find(assetId); found != cache.end())
			{
				MonoObject* object = mono_gchandle_get_target(found->second.handle);
				if (object && !ec && found->second.writeTime == writeTime)
				{
					if (mono_object_isinst(object, wanted))
						return object;
					failure = "'" + entry->virtualPath + "' is a " + FullClassName(mono_object_get_class(object)) +
					          ", not a " + FullClassName(wanted);
					return nullptr;
				}
				mono_gchandle_free(found->second.handle); // the file changed: read it again
				cache.erase(found);
			}
			if (DataAssetsLoading().count(assetId))
			{
				failure = "'" + entry->virtualPath + "' refers back to itself";
				return nullptr;
			}

			DataAssetFile file;
			if (!ReadDataAssetFile(*entry, file, failure))
				return nullptr;
			MonoClass* klass = mono_class_from_name(mono_class_get_image(wanted), file.nameSpace.c_str(),
			                                        file.className.c_str());
			const std::string className = (file.nameSpace.empty() ? "" : file.nameSpace + ".") + file.className;
			if (!klass)
			{
				failure = "'" + entry->virtualPath + "' is a " + className + ", which is not in " +
				          mono_image_get_name(mono_class_get_image(wanted)) + " (or no longer exists)";
				return nullptr;
			}
			if (klass != wanted && !mono_class_is_subclass_of(klass, wanted, false))
			{
				failure = "'" + entry->virtualPath + "' is a " + className + ", not a " + FullClassName(wanted);
				return nullptr;
			}
			MonoMethod* constructor = DefaultConstructor(klass);
			if ((mono_class_get_flags(klass) & MONO_TYPE_ATTR_ABSTRACT) || !constructor)
			{
				failure = className + " needs to be a non-abstract class with a public no-argument constructor";
				return nullptr;
			}

			// Construct (runs the C# field initializers), stamp its guid, then the saved fields.
			GcRoot object(mono_object_new(domain, klass));
			if (!object.Get())
			{
				failure = "could not create a " + className;
				return nullptr;
			}
			{
				ManagedCallScope scope;
				MonoObject* exception = nullptr;
				mono_runtime_invoke(constructor, object.Get(), nullptr, &exception);
				if (exception)
				{
					failure = className + " constructor threw: " + ManagedException(exception);
					return nullptr;
				}
			}
			if (MonoClassField* id = mono_class_get_field_from_name(klass, "assetId"))
				mono_field_set_value(object.Get(), id, &assetId);
			DataAssetsLoading().insert(assetId);
			const bool written = WriteFields(domain, object.Get(), klass, file.fields, failure);
			DataAssetsLoading().erase(assetId);
			if (!written)
			{
				failure = "'" + entry->virtualPath + "': " + failure;
				return nullptr;
			}
			cache[assetId] = {mono_gchandle_new(object.Get(), false), writeTime};
			return object.Get();
		}

		/*********************************************************************
		 \brief  Finds a lifecycle callback (OnCreate / OnUpdate / OnDestroy) and checks
		         that it is public, returns void and is not `async`.
		 *********************************************************************/
		MonoMethod* LifecycleMethod(MonoDomain* domain, MonoClass* type, const char* name,
		                            const std::vector<ScriptValue>& arguments, std::string& error)
		{
			auto* method = FindMethod(type, name, false, arguments, error);
			if (!method ||
			    ManagedKind(mono_signature_get_return_type(mono_method_signature(method))) != ValueKind::Void)
			{
				error = std::string("Lifecycle requires public instance void ") + name +
				        (arguments.empty() ? "()" : "(float)");
				return nullptr;
			}
			// async void looks like void in a signature but can outlive this call
			// and raise exceptions outside mono_runtime_invoke's exception guard.
			auto* marker = mono_class_from_name(mono_get_corlib(), "System.Runtime.CompilerServices",
			                                    "AsyncStateMachineAttribute");
			if (!marker)
			{
				error = "Framework async-method metadata is unavailable";
				return nullptr;
			}
			GcRoot reflected(reinterpret_cast<MonoObject*>(mono_method_get_object(domain, method, type)));
			GcRoot attribute(
			    reinterpret_cast<MonoObject*>(mono_type_get_object(domain, mono_class_get_type(marker))));
			uint8_t inherit = 0;
			void* parameters[] = {attribute.Get(), &inherit};
			GcRoot defined;
			if (!Reflect(reflected.Get(), "IsDefined", 2, parameters, defined, error) || !defined.Get())
				return nullptr;
			if (*static_cast<uint8_t*>(mono_object_unbox(defined.Get())))
			{
				error = std::string("Lifecycle callbacks must be synchronous; async void is unsupported: ") +
				        name;
				return nullptr;
			}
			return method;
		}

		/*********************************************************************
		 \brief  Startup self-test: calls System.Math.Abs(-314159) and checks the
		         result is 314159, proving Mono can JIT and run C# code.
		 *********************************************************************/
		bool CheckManagedExecution(std::string& error)
		{
			// Execute a known BCL method through Mono's JIT. This verifies managed
			// execution without adding an assembly loader or gameplay API in S1.
			auto* descriptor = mono_method_desc_new("System.Math:Abs(int)", true);
			if (!descriptor)
			{
				error = "Could not create the managed verification descriptor";
				return false;
			}
			auto* method = mono_method_desc_search_in_image(descriptor, mono_get_corlib());
			mono_method_desc_free(descriptor);
			if (!method)
			{
				error = "System.Math.Abs(Int32) is unavailable in the deployed framework";
				return false;
			}
			int32_t input = -314159;
			void* arguments[] = {&input};
			ManagedCallScope scope;
			MonoObject* exception = nullptr;
			auto* result = mono_runtime_invoke(method, nullptr, arguments, &exception);
			if (exception)
			{
				auto* type = mono_object_get_class(exception);
				error = std::string("Managed verification threw ") + mono_class_get_namespace(type) + "." +
				        mono_class_get_name(type);
				return false;
			}
			if (!result || mono_object_get_class(result) != mono_get_int32_class() ||
			    *static_cast<int32_t*>(mono_object_unbox(result)) != 314159)
			{
				error = "Managed verification returned an unexpected result";
				return false;
			}
			CRU_INFO("[Scripting] Managed execution verified: System.Math.Abs(-314159) = 314159");
			return true;
		}
#endif
	}

	// ======================================================================
	// 5. ScriptRuntime::Impl - everything the runtime owns
	// ======================================================================
	// The public handles (ScriptAssemblyHandle etc.) are just keys into the
	// maps below. Mono pointers never leave this file.
	struct ScriptRuntime::Impl
	{
		ScriptRuntimeState state = ScriptRuntimeState::NotStarted;
		std::string version, error;
		bool verified = false;
#if CRUCIBLE_WITH_MONO
		MonoDomain* root = nullptr;    // created once by Initialize, never unloaded (framework only)
		MonoDomain* scripts = nullptr; // holds every script DLL and object; replaced by ReloadScripts
		std::thread::id ownerThread;
		uint64_t reloadCount = 0;      // bumped by every successful ReloadScripts
		std::optional<ScriptingConfig> configured; // last CreateConfiguredInstances config, recreated on reload

		/*********************************************************************
		 \brief  The domain user code runs in: the script domain once it exists.
		 *********************************************************************/
		MonoDomain* Domain() const
		{
			return scripts ? scripts : root;
		}

		// A loaded DLL.
		struct Assembly
		{
			std::filesystem::path path;
			std::string name;
			MonoAssembly* assembly;
			MonoImage* image;
		};

		// A C# object kept alive by a strong GC handle (CreateObject).
		struct Object
		{
			uint32_t handle;
			MonoClass* type;
		};

		// Counters used to hand out new handle values, and the owned records.
		uint64_t nextAssembly = 1, nextObject = 1;
		std::map<uint64_t, Assembly> assemblies;
		std::map<uint64_t, Object> objects;

		// Caches: classes already checked by ValidateMembers, and Inspector
		// default field values per class.
		std::set<MonoClass*> validatedClasses;
		std::map<MonoClass*, std::vector<ScriptFieldValue>> fieldDefaults;
		// Per script class: EntityScript.DispatchUIEvent if the class overrides a UI
		// callback (OnButtonClicked / OnSliderChanged / OnUIAction), else nullptr.
		std::map<MonoClass*, MonoMethod*> uiListeners;
		// Same for the physics callbacks (OnCollisionEnter/Exit, OnTriggerEnter/Exit).
		std::map<MonoClass*, MonoMethod*> physicsListeners;
		// Same for OnAnimationEvent (animation plan step 3).
		std::map<MonoClass*, MonoMethod*> animationListeners;
		// Same for the network callbacks (OnNetworkStarted/Stopped, OnPeer*, OnNetworkCommand).
		std::map<MonoClass*, MonoMethod*> networkListeners;

		// A script instance: its object plus the three cached callbacks.
		struct Instance
		{
			ScriptInstanceInfo info;
			ScriptObjectHandle object;
			MonoMethod* create = nullptr;
			MonoMethod* update = nullptr;
			MonoMethod* destroy = nullptr;
			void* updateThunk = nullptr; // direct native entry point for `update` (see CallUpdate)
			bool started = true;         // false until a deferred OnCreate has run (StartEntityInstance)
		};
		uint64_t nextInstance = 1;
		std::map<uint64_t, Instance> instances;

		/*********************************************************************
		 \brief  Looks up an instance by handle; fails with "stale handle" if unknown.
		 *********************************************************************/
		Instance* GetInstance(ScriptInstanceHandle handle)
		{
			const auto found = instances.find(handle.value);
			if (found == instances.end())
			{
				Fail("Unknown or stale script instance handle");
				return nullptr;
			}
			return &found->second;
		}

		/*********************************************************************
		 \brief  "Namespace.Class [id]" text used in log and error messages.
		 *********************************************************************/
		std::string Label(const Instance& instance) const
		{
			return (instance.info.nameSpace.empty() ? "" : instance.info.nameSpace + ".") +
			       instance.info.name + " [" + std::to_string(instance.info.handle.value) + "]";
		}

		/*********************************************************************
		 \brief  Calls one lifecycle method (OnCreate/OnUpdate/OnDestroy) on an
		         instance. Error messages are prefixed with the instance label.
		 *********************************************************************/
		bool Callback(Instance& instance, MonoMethod* method, const char* name,
		              const std::vector<ScriptValue>& arguments, std::string& failure)
		{
			const auto found = objects.find(instance.object.value);
			if (found == objects.end())
			{
				failure = Label(instance) + ": managed object was released";
				return false;
			}
			ScriptValue result;
			auto* target = mono_gchandle_get_target(found->second.handle);
			if (!target)
			{
				failure = Label(instance) + ": managed object was released";
				return false;
			}
			if (!CallManaged(Domain(), method, target, arguments, result, failure))
			{
				failure = Label(instance) + " " + name + ": " + failure;
				return false;
			}
			return true;
		}

		/*********************************************************************
		 \brief  Frees an object's GC handle so C# may collect it, and clears the handle.
		 *********************************************************************/
		void ReleaseObject(ScriptObjectHandle& object)
		{
			const auto found = objects.find(object.value);
			if (found != objects.end())
			{
				mono_gchandle_free(found->second.handle);
				objects.erase(found);
			}
			object = {};
		}

		/*********************************************************************
		 \brief  Calls OnDestroy and then releases the object. The object is always
		         released, even if OnDestroy throws.
		 *********************************************************************/
		bool Dispose(Instance& instance, std::string& failure)
		{
			if (!instance.object)
				return true; // fault cleanup already attempted OnDestroy
			if (!instance.started)
			{
				ReleaseObject(instance.object); // OnCreate never ran, so no OnDestroy either
				return true;
			}
			bool success;
			try
			{
				success = Callback(instance, instance.destroy, "OnDestroy", {}, failure);
			}
			catch (...)
			{
				ReleaseObject(instance.object);
				throw;
			}
			ReleaseObject(instance.object); // release even when managed teardown throws
			return success;
		}

		/*********************************************************************
		 \brief  Disposes every instance, newest first, and clears the list. Returns
		         false (first error in `error`) if any OnDestroy failed.
		 *********************************************************************/
		bool StopInstances()
		{
			std::string firstError;
			for (auto it = instances.rbegin(); it != instances.rend(); ++it)
			{
				std::string failure;
				if (!Dispose(it->second, failure))
				{
					if (firstError.empty())
						firstError = failure;
					Fail(failure);
				}
				CRU_INFO("[Scripting] Stopped lifecycle instance {} after {} updates", Label(it->second),
				         it->second.info.updateCount);
			}
			instances.clear();
			error = std::move(firstError);
			return error.empty();
		}

		/*********************************************************************
		 \brief  Calls OnUpdate on one instance if it is Running. If OnUpdate throws,
		         the instance becomes Faulted, OnDestroy is attempted once and the
		         error is stored in instance.info.lastError.
		 *********************************************************************/
		/*********************************************************************
		 \brief  Calls OnUpdate(deltaTime) through its unmanaged thunk: a native
		         function pointer Mono generates for the method, so each frame skips
		         mono_runtime_invoke's argument boxing and reflection-style dispatch.
		         Falls back to Callback() if no thunk was created.
		 *********************************************************************/
		bool CallUpdate(Instance& instance, float deltaTime, std::string& failure)
		{
			if (!instance.updateThunk)
				return Callback(instance, instance.update, "OnUpdate", {deltaTime}, failure);
			const auto found = objects.find(instance.object.value);
			auto* target = found == objects.end() ? nullptr : mono_gchandle_get_target(found->second.handle);
			if (!target)
			{
				failure = Label(instance) + ": managed object was released";
				return false;
			}
			// Instance method thunk signature: (this, arguments..., MonoException** out).
			using UpdateThunk = void (*)(MonoObject*, float, MonoException**);
			MonoException* exception = nullptr;
			{
				ManagedCallScope scope;
				reinterpret_cast<UpdateThunk>(instance.updateThunk)(target, deltaTime, &exception);
			}
			if (exception)
			{
				failure = Label(instance) + " OnUpdate: " + ManagedException(reinterpret_cast<MonoObject*>(exception));
				return false;
			}
			return true;
		}

		bool Step(Instance& instance, float deltaTime)
		{
			if (instance.info.state != ScriptInstanceState::Running)
				return true;
			std::string failure;
			if (!CallUpdate(instance, deltaTime, failure))
			{
				instance.info.state = ScriptInstanceState::Faulted;
				std::string cleanup;
				if (!Dispose(instance, cleanup))
					failure += "\nCleanup also failed: " + cleanup;
				instance.info.lastError = failure;
				return Fail(failure);
			}
			++instance.info.updateCount;
			instance.info.elapsedSeconds += deltaTime;
			error.clear();
			return true;
		}

		/*********************************************************************
		 \brief  Looks up a loaded DLL by handle; fails with "stale handle" if unknown.
		 *********************************************************************/
		Assembly* GetAssembly(ScriptAssemblyHandle handle)
		{
			const auto found = assemblies.find(handle.value);
			if (found == assemblies.end())
			{
				Fail("Unknown or stale assembly handle");
				return nullptr;
			}
			return &found->second;
		}

		/*********************************************************************
		 \brief  Finds "Namespace.Class" in a DLL (via Assembly.GetType), checks it is a
		         supported class, and validates its members once per class.
		 *********************************************************************/
		MonoClass* GetClass(Assembly& assembly, const std::string& space, const std::string& name)
		{
			if (name.empty() || name.find('\0') != std::string::npos || space.find('\0') != std::string::npos)
			{
				Fail("Invalid managed class name");
				return nullptr;
			}
			const auto fullName = space.empty() ? name : space + "." + name;
			std::wstring wide;
			if (!ToUtf16(fullName, wide))
			{
				Fail("Class name is not valid UTF-8");
				return nullptr;
			}
			GcRoot owner(reinterpret_cast<MonoObject*>(mono_assembly_get_object(Domain(), assembly.assembly)));
			GcRoot text(reinterpret_cast<MonoObject*>(mono_string_new_utf16(
			    Domain(), reinterpret_cast<const mono_unichar2*>(wide.data()), int32_t(wide.size()))));
			uint8_t throwOnError = 1;
			void* arguments[] = {text.Get(), &throwOnError};
			GcRoot reflectedType;
			std::string failure;
			if (!Reflect(owner.Get(), "GetType", 2, arguments, reflectedType, failure) ||
			    !reflectedType.Get())
			{
				Fail("Resolving " + fullName + ": " + failure);
				return nullptr;
			}
			auto* type = mono_class_from_mono_type(
			    mono_reflection_type_get_type(reinterpret_cast<MonoReflectionType*>(reflectedType.Get())));
			if (!type || !SupportedClass(type))
			{
				Fail("Class is unsupported (requires a public top-level nongeneric reference class): " +
				     fullName);
				return nullptr;
			}
			if (!validatedClasses.contains(type))
			{
				if (!ValidateMembers(reflectedType.Get(), failure))
				{
					Fail("Resolving members of " + fullName + ": " + failure);
					return nullptr;
				}
				validatedClasses.insert(type);
			}
			return type;
		}

		/*********************************************************************
		 \brief  Drops every object, instance and cache WITHOUT calling OnDestroy.
		         Used right before Mono itself is shut down.
		 *********************************************************************/
		void ReleaseManaged()
		{
			ForgetDataAssets(); // their objects belong to the domain being released
			instances.clear();
			for (const auto& [id, object] : objects)
			{
				(void)id;
				mono_gchandle_free(object.handle);
			}
			objects.clear();
			fieldDefaults.clear();
			uiListeners.clear();
			physicsListeners.clear();
			animationListeners.clear();
			networkListeners.clear();
			validatedClasses.clear();
			assemblies.clear(); // metadata/images are owned by Mono until final cleanup
		}

		/*********************************************************************
		 \brief  Creates a fresh, empty script domain and makes it current, so the
		         next LoadAssembly loads into it.
		 *********************************************************************/
		bool CreateScriptDomain(std::string& failure)
		{
			char name[] = "Crucible.Scripts";
			{
				ManagedCallScope scope; // domain setup runs framework code
				scripts = mono_domain_create_appdomain(name, nullptr);
			}
			if (!scripts)
			{
				failure = "Mono could not create the script domain";
				return false;
			}
			if (!mono_domain_set(scripts, false))
			{
				failure = "Mono could not switch to the script domain";
				return false;
			}
			return true;
		}

		/*********************************************************************
		 \brief  Unloads the script domain: every script DLL and object in it goes
		         (Mono aborts any threads a script started). Call ReleaseManaged()
		         first - nothing may still point into it.
		 \return false if Mono still knows the domain afterwards (it was not
		         unloaded).
		 \note   mono_domain_unload, not mono_domain_try_unload: called from native
		         code, try_unload aborts the process in Mono 6.8 ("Cannot transition
		         thread ... from STATE_BLOCKING"), because it skips the GC-state
		         switch that mono_domain_unload performs. Verified with a reload test harness;
		         mono_domain_unload does not report errors, so success is checked
		         by looking the domain up by id afterwards.
		 *********************************************************************/
		bool UnloadScriptDomain(std::string& failure)
		{
			if (!scripts)
				return true;
			MonoDomain* old = scripts;
			scripts = nullptr;
			const int32_t id = mono_domain_get_id(old);
			mono_domain_set(root, false);
			{
				ManagedCallScope scope; // finalizers in the old domain run here
				mono_domain_unload(old);
			}
			if (mono_domain_get_by_id(id))
			{
				failure = "Mono did not unload the old script domain";
				return false;
			}
			mono_gc_collect(mono_gc_max_generation());
			return true;
		}
#endif

		/*********************************************************************
		 \brief  Stores and logs an error message. Always returns false, so callers
		         can write `return data.Fail("...");`.
		 *********************************************************************/
		bool Fail(const std::string& message)
		{
			error = message;
			CRU_ERROR("[Scripting] {}", error);
			return false;
		}

		/*********************************************************************
		 \brief  Guard at the start of every public function: Mono must be Running,
		         we must be on the thread that started it, and we must not be inside
		         a C# call already (no re-entry).
		 *********************************************************************/
		bool Ready()
		{
			if (state != ScriptRuntimeState::Running)
				return Fail("Managed operation requires a running Mono host");
#if CRUCIBLE_WITH_MONO
			if (ownerThread != std::this_thread::get_id())
				return Fail("Managed operations must use the Mono initialization thread");
			if (managedCallDepth)
				return Fail("Cannot re-enter the managed host during managed execution");
#endif
			error.clear();
			return true;
		}
	};

	// ======================================================================
	// 6. ScriptRuntime public functions
	// ======================================================================
	// --- Construction and simple accessors
	ScriptRuntime::ScriptRuntime()
	    : m_impl(std::make_unique<Impl>())
	{
	}
	ScriptRuntime::~ScriptRuntime()
	{
		Shutdown();
	}
	bool ScriptRuntime::IsBuiltWithMono() noexcept
	{
		return CRUCIBLE_WITH_MONO != 0;
	}
	ScriptRuntimeState ScriptRuntime::State() const noexcept
	{
		return m_impl->state;
	}
	bool ScriptRuntime::IsRunning() const noexcept
	{
		return State() == ScriptRuntimeState::Running;
	}
	bool ScriptRuntime::ManagedExecutionVerified() const noexcept
	{
		return m_impl->verified;
	}
	const std::string& ScriptRuntime::Version() const noexcept
	{
		return m_impl->version;
	}
	const std::string& ScriptRuntime::LastError() const noexcept
	{
		return m_impl->error;
	}

	// --- Lifetime

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Steps are marked below.
	 *********************************************************************/
	bool ScriptRuntime::Initialize(const ScriptingConfig& config)
	{
		auto& data = *m_impl;
#if CRUCIBLE_WITH_MONO

		// Step 1: refuse calls from inside C# or from another thread; a second
		// Initialize on an already-running host just succeeds.
		// Reject before the process mutex: teardown can run managed finalizers
		// or callbacks while holding it, including callbacks into another host.
		if (managedCallDepth)
			return data.Fail("Cannot initialize the managed host during managed execution");
		if (runtimeOwnerThread != std::thread::id{} && runtimeOwnerThread != std::this_thread::get_id())
			return data.Fail("Mono lifecycle calls must use the initialization thread");
		std::lock_guard lock(runtimeGate);
		if (data.root)
		{
			if (data.ownerThread == std::this_thread::get_id())
			{
				data.error.clear();
				return true;
			}
			data.error = "Mono lifecycle calls must use the initialization thread";
			CRU_ERROR("[Scripting] {}", data.error);
			return false;
		}
#endif

		// Step 2: scripting switched off in the config, or Mono not compiled in.
		// Both are "success": the engine runs normally without C#.
		data.error.clear();
		data.verified = false;
		if (!config.enabled)
		{
			data.state = ScriptRuntimeState::Disabled;
			CRU_INFO("[Scripting] Disabled by engine configuration");
			return true;
		}
#if !CRUCIBLE_WITH_MONO
		data.state = ScriptRuntimeState::Unavailable;
		CRU_INFO("[Scripting] Mono is not included in this build (CRUCIBLE_ENABLE_MONO=OFF)");
		return true;
#else
		auto fail = [&data](std::string error)
		{
			data.error = std::move(error);
			data.state = ScriptRuntimeState::Failed;
			CRU_ERROR("[Scripting] {}", data.error);
			return false;
		};
		if (processRuntime != ProcessRuntime::NeverStarted)
			return fail(
			    processRuntime == ProcessRuntime::Active
			        ? "Another Mono host is already active in this process"
			        : "Mono has been shut down; restart the application before initializing it again");
		try
		{
			// Step 3: find the deployed Mono folder (next to the exe) and check the
			// files Mono needs are really there.
			if (config.runtimeDirectory.empty())
				return fail("scripting.runtimeDirectory must not be empty");
			const std::u8string directoryUtf8(config.runtimeDirectory.begin(), config.runtimeDirectory.end());
			auto directory = std::filesystem::path(directoryUtf8);
			if (directory.is_relative())
				directory = ExecutableDirectory() / directory;
			directory = std::filesystem::absolute(directory).lexically_normal();
			for (const auto* file :
			     {"lib/mono/4.5/mscorlib.dll", "etc/mono/config", "etc/mono/4.0/machine.config"})
			{
				if (!std::filesystem::is_regular_file(directory / file))
					return fail("Mono deployment is incomplete: missing " + Utf8(directory / file));
			}
			const auto library = Utf8(directory / "lib");
			const auto configuration = Utf8(directory / "etc");
			const auto configFile = Utf8(directory / "etc/mono/config");

			// Step 4: route Mono's log to ours and tell Mono where its files are.
			mono_trace_set_log_handler(MonoLog, nullptr);
			mono_set_dirs(library.c_str(), configuration.c_str());
			mono_config_parse(configFile.c_str());
			// Even a failed JIT initialization may have changed process-global state.
			processRuntime = ProcessRuntime::Finished;
			data.ownerThread = std::this_thread::get_id();
			runtimeOwnerThread = data.ownerThread;

			// Step 5: start the JIT and create the root domain all C# runs in.
			data.root = mono_jit_init_version("Crucible.Root", "v4.0.30319");
			if (!data.root)
				return fail("Mono could not initialize its CLR v4 root domain");
			processRuntime = ProcessRuntime::Active;

			// Step 6: register internal calls (C# extern method name -> C++ function),
			// before any user DLL is loaded. New bindings go in ScriptBindings.cpp.
			ScriptBindings::RegisterAll();
			if (char* version = mono_get_runtime_build_info())
			{
				data.version = version;
				mono_free(version);
			}
			CRU_INFO("[Scripting] Mono {} initialized from {}", data.version, Utf8(directory));

			// Step 7: optional self-test.
			// Bindings are registered before user assemblies. Core attaches the
			// animation adapter only after the existing world/systems are ready.
			if (config.verifyManagedExecution && !CheckManagedExecution(data.error))
			{
				CleanupDomain(data.root);
				data.root = nullptr;
				processRuntime = ProcessRuntime::Finished;
				return fail(data.error);
			}
			data.verified = config.verifyManagedExecution;

			// Step 8: the script domain. Every script DLL and object lives here, so
			// ReloadScripts can unload it and start over; the root domain stays.
			std::string domainError;
			if (!data.CreateScriptDomain(domainError))
			{
				data.scripts = nullptr; // freed with the root domain
				CleanupDomain(data.root);
				data.root = nullptr;
				processRuntime = ProcessRuntime::Finished;
				return fail(domainError);
			}
			data.state = ScriptRuntimeState::Running;
			return true;
		}
		catch (const std::exception& exception)
		{
			if (data.root)
			{
				data.ReleaseManaged();
				data.scripts = nullptr; // freed with the root domain
				CleanupDomain(data.root);
				data.root = nullptr;
				processRuntime = ProcessRuntime::Finished;
			}
			return fail(exception.what());
		}
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Refuses to run from inside C# or from the wrong
	         thread. Otherwise: disconnects bindings, calls OnDestroy on all
	         instances, releases everything and shuts Mono down permanently.
	 *********************************************************************/
	void ScriptRuntime::Shutdown() noexcept
	{
#if CRUCIBLE_WITH_MONO
		auto& data = *m_impl;
		if (!data.root)
			return;
		if (managedCallDepth)
		{
			try
			{
				CRU_ERROR("[Scripting] Shutdown refused during managed execution");
			}
			catch (...)
			{
			}
			return;
		}
		if (data.ownerThread != std::this_thread::get_id())
		{
			// Do not clean up a runtime from an unregistered/wrong native thread.
			// The owner must retry on its initialization thread before destroying the host.
			try
			{
				CRU_ERROR("[Scripting] Shutdown refused: use the Mono initialization thread");
			}
			catch (...)
			{
			}
			return;
		}
		std::lock_guard lock(runtimeGate);
		ScriptBindings::ClearAll();
		try
		{
			data.error.clear();
			data.StopInstances();
		}
		catch (...)
		{
			try
			{
				CRU_ERROR("[Scripting] Native failure while disposing script instances");
			}
			catch (...)
			{
			}
		}
		data.ReleaseManaged();
		std::string unloadError;
		if (!data.UnloadScriptDomain(unloadError))
		{
			try
			{
				CRU_ERROR("[Scripting] Unloading the script domain at shutdown failed: {}", unloadError);
			}
			catch (...)
			{
			}
		}
		CleanupDomain(data.root);
		data.root = nullptr;
		processRuntime = ProcessRuntime::Finished;
		data.state = ScriptRuntimeState::Stopped;
		data.verified = false;
		try
		{
			CRU_INFO("[Scripting] Mono runtime shut down");
		}
		catch (...)
		{
		}
#endif
	}

	// --- Raw access

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Steps are marked below.
	 *********************************************************************/
	bool ScriptRuntime::LoadAssembly(const std::string& path, ScriptAssemblyHandle& assembly)
	{
		assembly = {};
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		try
		{
			// Resolve the path (relative = next to the exe) and check the file exists.
			if (path.empty() || path.find('\0') != std::string::npos)
				return data.Fail("Invalid managed assembly path");
			std::filesystem::path file(std::u8string(path.begin(), path.end()));
			if (file.is_relative())
				file = ExecutableDirectory() / file;
			file = std::filesystem::weakly_canonical(file);
			if (!std::filesystem::is_regular_file(file))
				return data.Fail("Managed assembly not found: " + Utf8(file));

			// Same file already loaded: return the existing handle.
			for (const auto& [id, loaded] : data.assemblies)
			{
				std::error_code comparisonError;
				if (std::filesystem::equivalent(file, loaded.path, comparisonError))
				{
					assembly.value = id;
					return true;
				}
			}

			// Read the DLL into memory and give Mono that copy. Mono then never holds the
			// file open, so a script build can replace it while the Editor is running.
			// (The running app keeps using the copy it loaded until it restarts.)
			MonoImageOpenStatus status = MONO_IMAGE_OK;
			const auto filename = Utf8(file);
			std::vector<char> bytes;
			if (!ReadFileBytes(file, bytes))
				return data.Fail("Cannot read managed assembly " + filename);
			struct ImageRef
			{
				MonoImage* image;
				~ImageRef()
				{
					if (image)
						mono_image_close(image);
				}
			};
			// need_copy = true: Mono keeps its own copy, so `bytes` can be freed. The name is
			// the real path, so error messages and the identity check below still use it.
			ImageRef image{mono_image_open_from_data_with_name(bytes.data(), static_cast<uint32_t>(bytes.size()),
			                                                   true, &status, false, filename.c_str())};
			if (!image.image)
				return data.Fail("Cannot read managed assembly " + filename + ": " +
				                 mono_image_strerror(status));
			const auto* definition = mono_image_get_table_info(image.image, MONO_TABLE_ASSEMBLY);
			if (mono_table_info_get_rows(definition) != 1)
				return data.Fail("Expected a managed assembly, not a native DLL or netmodule: " + filename);
			const std::string name = mono_metadata_string_heap(
			    image.image, mono_metadata_decode_row_col(definition, 0, MONO_ASSEMBLY_NAME));

			// Reject DLLs built for modern .NET (Core / 5+); they need the Mono 4.5 profile.
			const auto* references = mono_image_get_table_info(image.image, MONO_TABLE_ASSEMBLYREF);
			for (int row = 0; row < mono_table_info_get_rows(references); ++row)
			{
				const std::string reference = mono_metadata_string_heap(
				    image.image, mono_metadata_decode_row_col(references, row, MONO_ASSEMBLYREF_NAME));
				const uint32_t major =
				    mono_metadata_decode_row_col(references, row, MONO_ASSEMBLYREF_MAJOR_VERSION);
				if (reference == "System.Private.CoreLib" || (reference == "System.Runtime" && major >= 5))
					return data.Fail(
					    "Assembly targets modern .NET; rebuild for the Mono framework profile: " + filename);
			}

			// Reject a different file with the same assembly name (Mono would confuse them).
			for (const auto& [id, loaded] : data.assemblies)
			{
				(void)id;
				if (_stricmp(name.c_str(), loaded.name.c_str()) == 0)
					return data.Fail(
					    "An assembly with this name is already loaded from another path; restart to replace it: " +
					    name);
			}

			// Load this DLL's dependencies that sit next to it the same way first (e.g.
			// Crucible.Scripts needs Crucible.ScriptCore). Otherwise Mono would find them
			// itself and open them from disk, locking those files.
			for (int row = 0; row < mono_table_info_get_rows(references); ++row)
			{
				const std::string reference = mono_metadata_string_heap(
				    image.image, mono_metadata_decode_row_col(references, row, MONO_ASSEMBLYREF_NAME));
				const bool alreadyLoaded = std::any_of(data.assemblies.begin(), data.assemblies.end(),
				                                       [&](const auto& entry)
				                                       {
					                                       return _stricmp(entry.second.name.c_str(),
					                                                       reference.c_str()) == 0;
				                                       });
				const auto sibling = file.parent_path() / std::filesystem::path(std::u8string(
				                                              reference.begin(), reference.end()) + u8".dll");
				std::error_code siblingError;
				if (alreadyLoaded || !std::filesystem::is_regular_file(sibling, siblingError))
					continue; // framework assemblies (System, mscorlib) come from Mono's own folder
				ScriptAssemblyHandle dependency;
				if (!LoadAssembly(Utf8(sibling), dependency))
					return false; // LoadAssembly already reported why
			}

			// Actually load it into Mono, then double-check Mono loaded THIS file.
			auto* loaded = mono_assembly_load_from_full(image.image, filename.c_str(), &status, false);
			if (!loaded)
				return data.Fail("Cannot load managed assembly " + filename + ": " +
				                 mono_image_strerror(status));
			auto* loadedImage = mono_assembly_get_image(loaded);
			for (const auto& [id, previous] : data.assemblies)
			{
				(void)id;
				if (previous.assembly == loaded)
					return data.Fail(
					    "Mono resolved this file to an already loaded assembly; restart to replace it");
			}
			// Reject Mono identity unification with an assembly loaded by a dependency.
			const char* actualPath = mono_image_get_filename(loadedImage);
			if (actualPath &&
			    !std::filesystem::equivalent(file, std::filesystem::path(std::u8string(
			                                           actualPath, actualPath + std::strlen(actualPath)))))
				return data.Fail(
				    "Assembly identity is already bound to another file; restart to replace it: " + name);

			// Record it and hand back a handle.
			const uint64_t id = data.nextAssembly++;
			data.assemblies.emplace(id, Impl::Assembly{file, name, loaded, loadedImage});
			assembly.value = id;
			CRU_INFO("[Scripting] Loaded managed assembly {} from {} (in-memory copy)", name, filename);
			return true;
		}
		catch (const std::filesystem::filesystem_error& exception)
		{
			return data.Fail(exception.what());
		}
#else
		(void)path;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Uses Assembly.GetExportedTypes, keeps supported
	         classes and validates their members.
	 *********************************************************************/
	bool ScriptRuntime::DiscoverClasses(ScriptAssemblyHandle assembly, std::vector<ScriptClassInfo>& classes)
	{
		classes.clear();
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* loaded = data.GetAssembly(assembly);
		if (!loaded)
			return false;
		GcRoot owner(reinterpret_cast<MonoObject*>(mono_assembly_get_object(data.Domain(), loaded->assembly)));
		GcRoot exported;
		std::string error;
		if (!Reflect(owner.Get(), "GetExportedTypes", 0, nullptr, exported, error) || !exported.Get())
			return data.Fail("Discovering classes in " + loaded->name + ": " + error);
		auto* array = reinterpret_cast<MonoArray*>(exported.Get());
		std::vector<ScriptClassInfo> found;
		for (uintptr_t index = 0; index < mono_array_length(array); ++index)
		{
			GcRoot reflected(mono_array_get(array, MonoObject*, index));
			auto* type = mono_class_from_mono_type(
			    mono_reflection_type_get_type(reinterpret_cast<MonoReflectionType*>(reflected.Get())));
			if (!type || !SupportedClass(type))
				continue;
			if (!data.validatedClasses.contains(type))
			{
				if (!ValidateMembers(reflected.Get(), error))
					return data.Fail("Discovering members in " + loaded->name + ": " + error);
				data.validatedClasses.insert(type);
			}
			found.push_back({mono_class_get_namespace(type), mono_class_get_name(type),
			                 bool(mono_class_get_flags(type) & MONO_TYPE_ATTR_ABSTRACT),
			                 DefaultConstructor(type) != nullptr});
		}
		classes = std::move(found);
		return true;
#else
		(void)assembly;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Builds the object with Activator.CreateInstance
	         so constructor exceptions are caught and reported.
	 *********************************************************************/
	bool ScriptRuntime::CreateObject(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                 const std::string& name, ScriptObjectHandle& object)
	{
		object = {};
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* loaded = data.GetAssembly(assembly);
		if (!loaded)
			return false;
		auto* type = data.GetClass(*loaded, nameSpace, name);
		if (!type)
			return false;
		if (mono_class_get_flags(type) & MONO_TYPE_ATTR_ABSTRACT)
			return data.Fail("Cannot instantiate an abstract/static class: " + name);
		if (!DefaultConstructor(type))
			return data.Fail("Class requires a public parameterless constructor: " + name);
		GcRoot reflected(
		    reinterpret_cast<MonoObject*>(mono_type_get_object(data.Domain(), mono_class_get_type(type))));
		auto* descriptor = mono_method_desc_new("System.Activator:CreateInstance(System.Type)", true);
		auto* constructor =
		    descriptor ? mono_method_desc_search_in_image(descriptor, mono_get_corlib()) : nullptr;
		if (descriptor)
			mono_method_desc_free(descriptor);
		if (!constructor)
			return data.Fail("Framework Activator.CreateInstance(Type) is unavailable");
		void* arguments[] = {reflected.Get()};
		ManagedCallScope scope;
		MonoObject* exception = nullptr;
		auto* created = mono_runtime_invoke(constructor, nullptr, arguments, &exception);
		if (exception)
			return data.Fail("Constructing " + name + ": " + ManagedException(exception));
		GcRoot instance(created);
		if (!instance.Get())
			return data.Fail("Mono could not allocate object: " + name);

		// Strong (non-pinned) GC handle keeps the object alive until DestroyObject.
		const uint32_t root = mono_gchandle_new(instance.Get(), false);
		try
		{
			object.value = data.nextObject++;
			data.objects.emplace(object.value, Impl::Object{root, type});
		}
		catch (...)
		{
			mono_gchandle_free(root);
			object = {};
			throw;
		}
		data.error.clear();
		return true;
#else
		(void)assembly;
		(void)nameSpace;
		(void)name;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Frees the GC handle; does not call OnDestroy.
	 *********************************************************************/
	bool ScriptRuntime::SetObjectFields(ScriptObjectHandle object, const std::vector<ScriptFieldValue>& fields)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		const auto found = data.objects.find(object.value);
		if (found == data.objects.end())
			return data.Fail("Unknown or stale managed object handle");
		std::string failure;
		if (!WriteFields(data.Domain(), mono_gchandle_get_target(found->second.handle), found->second.type, fields, failure))
			return data.Fail(failure);
		return true;
#else
		(void)object;
		(void)fields;
		return false;
#endif
	}

	bool ScriptRuntime::HasMethod(ScriptObjectHandle object, const std::string& method, int parameterCount)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		const auto found = data.objects.find(object.value);
		if (found == data.objects.end())
			return false;
		for (MonoClass* klass = found->second.type; klass; klass = mono_class_get_parent(klass))
			if (mono_class_get_method_from_name(klass, method.c_str(), parameterCount))
				return true;
		return false;
#else
		(void)object;
		(void)method;
		(void)parameterCount;
		return false;
#endif
	}

	bool ScriptRuntime::DestroyObject(ScriptObjectHandle& object)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		if (!object)
			return true;
		const auto found = data.objects.find(object.value);
		if (found == data.objects.end())
			return data.Fail("Unknown or stale managed object handle");
		mono_gchandle_free(found->second.handle);
		data.objects.erase(found);
		object = {};
		return true;
#else
		(void)object;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. FindMethod picks the overload, CallManaged runs it.
	 *********************************************************************/
	bool ScriptRuntime::Invoke(ScriptObjectHandle object, const std::string& method,
	                           const std::vector<ScriptValue>& arguments, ScriptValue& result)
	{
		result = std::monostate{};
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		const auto found = data.objects.find(object.value);
		if (found == data.objects.end())
			return data.Fail("Unknown or stale managed object handle");
		std::string error;
		auto* callable = FindMethod(found->second.type, method, false, arguments, error);
		if (!callable)
			return data.Fail(error);
		auto* target = mono_gchandle_get_target(found->second.handle);
		if (!target)
			return data.Fail("Managed object was released");
		if (!CallManaged(data.Domain(), callable, target, arguments, result, error))
			return data.Fail("Calling " + method + ": " + error);
		data.error.clear();
		return true;
#else
		(void)object;
		(void)method;
		(void)arguments;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Like Invoke, but with no target object.
	 *********************************************************************/
	bool ScriptRuntime::InvokeStatic(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                 const std::string& name, const std::string& method,
	                                 const std::vector<ScriptValue>& arguments, ScriptValue& result)
	{
		result = std::monostate{};
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* loaded = data.GetAssembly(assembly);
		if (!loaded)
			return false;
		auto* type = data.GetClass(*loaded, nameSpace, name);
		if (!type)
			return false;
		std::string error;
		auto* callable = FindMethod(type, method, true, arguments, error);
		if (!callable)
			return data.Fail(error);
		if (!CallManaged(data.Domain(), callable, nullptr, arguments, result, error))
			return data.Fail("Calling " + name + "." + method + ": " + error);
		data.error.clear();
		return true;
#else
		(void)assembly;
		(void)nameSpace;
		(void)name;
		(void)method;
		(void)arguments;
		return false;
#endif
	}

	// --- Instances and entity scripts

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Standalone instance (no entity).
	 *********************************************************************/
	bool ScriptRuntime::CreateInstance(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                   const std::string& name, ScriptInstanceHandle& instance, bool enabled)
	{
		return CreateInstanceImpl(assembly, nameSpace, name, instance, enabled, nullptr);
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Entity index 0 is the null entity and is rejected.
	 *********************************************************************/
	bool ScriptRuntime::CreateEntityInstance(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                         const std::string& name, uint32_t index, uint32_t generation,
	                                         ScriptInstanceHandle& instance)
	{
		const uint32_t identity[] = {index, generation};
		if (!index)
		{
			instance = {};
			return m_impl->Fail("An entity script requires a non-null owner");
		}
		return CreateInstanceImpl(assembly, nameSpace, name, instance, true, identity);
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Same as above, plus saved Inspector field values.
	 *********************************************************************/
	bool ScriptRuntime::CreateEntityInstance(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                         const std::string& name, uint32_t index, uint32_t generation,
	                                         ScriptInstanceHandle& instance,
	                                         const std::vector<ScriptFieldValue>& fields, bool deferOnCreate)
	{
		const uint32_t identity[] = {index, generation};
		if (!index)
		{
			instance = {};
			return m_impl->Fail("An entity script requires a non-null owner");
		}
		return CreateInstanceImpl(assembly, nameSpace, name, instance, true, identity, &fields, deferOnCreate);
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Runs a deferred OnCreate (Step 8 of
	         CreateInstanceImpl).
	 *********************************************************************/
	bool ScriptRuntime::StartEntityInstance(ScriptInstanceHandle instance)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (owned->started)
			return true;
		owned->started = true; // from here on OnDestroy is owed, even if OnCreate throws
		std::string failure;
		if (!data.Callback(*owned, owned->create, "OnCreate", {}, failure))
		{
			std::string cleanup;
			if (!data.Dispose(*owned, cleanup))
				failure += "\nCleanup also failed: " + cleanup;
			data.instances.erase(instance.value);
			return data.Fail(failure);
		}
		data.error.clear();
		return true;
#else
		(void)instance;
		return false;
#endif
	}

#if CRUCIBLE_WITH_MONO
	namespace
	{
		/*********************************************************************
		 \brief  EntityScript's internal dispatcher `dispatchName` if `type`
		         overrides any of `callbacks` ({name, parameter count}), else
		         nullptr. Cached per class in `cache`.
		 *********************************************************************/
		MonoMethod* FindListener(std::map<MonoClass*, MonoMethod*>& cache, MonoClass* type, const char* dispatchName,
		                         int dispatchParameters,
		                         std::initializer_list<std::pair<const char*, int>> callbacks)
		{
			const auto cached = cache.find(type);
			if (cached != cache.end())
				return cached->second;
			bool listens = false;
			MonoMethod* dispatch = nullptr;
			for (auto* klass = type; klass; klass = mono_class_get_parent(klass))
			{
				if (std::strcmp(mono_class_get_name(klass), "EntityScript") == 0 &&
				    std::strcmp(mono_class_get_namespace(klass), "Crucible") == 0)
				{
					dispatch = mono_class_get_method_from_name(klass, dispatchName, dispatchParameters);
					break;
				}
				// Only this class's own methods - an override is declared in the user's class.
				for (const auto& [name, parameters] : callbacks)
					if (mono_class_get_method_from_name(klass, name, parameters))
						listens = true;
			}
			return cache.emplace(type, listens ? dispatch : nullptr).first->second;
		}
	}
#endif

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Calls EntityScript.DispatchUIEvent, which
	         builds the Entity and calls the right virtual callback.
	 *********************************************************************/
	bool ScriptRuntime::DispatchUIEvent(ScriptInstanceHandle instance, int32_t kind, uint32_t index,
	                                    uint32_t generation, float value, const std::string& actionId)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		// Only running, started entity scripts hear UI events (like OnUpdate).
		if (!owned->info.entityOwned || !owned->started || owned->info.state != ScriptInstanceState::Running)
			return true;
		const auto object = data.objects.find(owned->object.value);
		if (object == data.objects.end())
			return true;

		// Does this class override a UI callback? Worked out once per class.
		MonoMethod* const dispatch = FindListener(data.uiListeners, object->second.type, "DispatchUIEvent", 5,
		                                          {{"OnButtonClicked", 1}, {"OnSliderChanged", 2}, {"OnUIAction", 1}});
		if (!dispatch)
			return true; // nothing to call

		const std::vector<ScriptValue> arguments{kind, std::bit_cast<int32_t>(index), std::bit_cast<int32_t>(generation),
		                                         value, actionId};
		std::string failure;
		if (!data.Callback(*owned, dispatch, "UI callback", arguments, failure))
		{
			// Same as an OnUpdate that throws: the script faults and is cleaned up.
			owned->info.state = ScriptInstanceState::Faulted;
			std::string cleanup;
			if (!data.Dispose(*owned, cleanup))
				failure += "\nCleanup also failed: " + cleanup;
			owned->info.lastError = failure;
			return data.Fail(failure);
		}
		data.error.clear();
		return true;
#else
		(void)instance;
		(void)kind;
		(void)index;
		(void)generation;
		(void)value;
		(void)actionId;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Calls EntityScript.DispatchPhysicsEvent,
	         which builds the Entity / Collision and calls the callback.
	 *********************************************************************/
	bool ScriptRuntime::DispatchPhysicsEvent(ScriptInstanceHandle instance, int32_t kind, uint32_t otherIndex,
	                                         uint32_t otherGeneration, const float point[3], const float normal[3],
	                                         float impactSpeed)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (!owned->info.entityOwned || !owned->started || owned->info.state != ScriptInstanceState::Running)
			return true;
		const auto object = data.objects.find(owned->object.value);
		if (object == data.objects.end())
			return true;

		MonoMethod* const dispatch =
		    FindListener(data.physicsListeners, object->second.type, "DispatchPhysicsEvent", 10,
		                 {{"OnCollisionEnter", 1}, {"OnCollisionExit", 1}, {"OnTriggerEnter", 1}, {"OnTriggerExit", 1}});
		if (!dispatch)
			return true; // nothing to call

		const std::vector<ScriptValue> arguments{kind,      std::bit_cast<int32_t>(otherIndex),
		                                         std::bit_cast<int32_t>(otherGeneration),
		                                         point[0],  point[1],
		                                         point[2],  normal[0],
		                                         normal[1], normal[2],
		                                         impactSpeed};
		std::string failure;
		if (!data.Callback(*owned, dispatch, "physics callback", arguments, failure))
		{
			// Same as an OnUpdate that throws: the script faults and is cleaned up.
			owned->info.state = ScriptInstanceState::Faulted;
			std::string cleanup;
			if (!data.Dispose(*owned, cleanup))
				failure += "\nCleanup also failed: " + cleanup;
			owned->info.lastError = failure;
			return data.Fail(failure);
		}
		data.error.clear();
		return true;
#else
		(void)instance;
		(void)kind;
		(void)otherIndex;
		(void)otherGeneration;
		(void)point;
		(void)normal;
		(void)impactSpeed;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Calls EntityScript.DispatchAnimationEvent,
	         which builds the AnimationEvent and calls OnAnimationEvent.
	 *********************************************************************/
	bool ScriptRuntime::DispatchAnimationEvent(ScriptInstanceHandle instance, int32_t kind, uint32_t sourceIndex,
	                                           uint32_t sourceGeneration, const std::string& name, const std::string& clip,
	                                           const std::string& state, float time, float duration, float number,
	                                           const std::string& text, uint64_t asset, int32_t layer)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (!owned->info.entityOwned || !owned->started || owned->info.state != ScriptInstanceState::Running)
			return true;
		const auto object = data.objects.find(owned->object.value);
		if (object == data.objects.end())
			return true;

		MonoMethod* const dispatch =
		    FindListener(data.animationListeners, object->second.type, "DispatchAnimationEvent", 13, {{"OnAnimationEvent", 1}});
		if (!dispatch)
			return true; // nothing to call

		// The 64-bit asset id goes as two 32-bit halves (ScriptValue has no 64-bit integer).
		const std::vector<ScriptValue> arguments{kind,
		                                         std::bit_cast<int32_t>(sourceIndex),
		                                         std::bit_cast<int32_t>(sourceGeneration),
		                                         name,
		                                         clip,
		                                         state,
		                                         time,
		                                         duration,
		                                         number,
		                                         text,
		                                         std::bit_cast<int32_t>(static_cast<uint32_t>(asset & 0xFFFFFFFFu)),
		                                         std::bit_cast<int32_t>(static_cast<uint32_t>(asset >> 32)),
		                                         layer};
		std::string failure;
		if (!data.Callback(*owned, dispatch, "animation callback", arguments, failure))
		{
			// Same as an OnUpdate that throws: the script faults and is cleaned up.
			owned->info.state = ScriptInstanceState::Faulted;
			std::string cleanup;
			if (!data.Dispose(*owned, cleanup))
				failure += "\nCleanup also failed: " + cleanup;
			owned->info.lastError = failure;
			return data.Fail(failure);
		}
		data.error.clear();
		return true;
#else
		(void)instance;
		(void)kind;
		(void)sourceIndex;
		(void)sourceGeneration;
		(void)name;
		(void)clip;
		(void)state;
		(void)time;
		(void)duration;
		(void)number;
		(void)text;
		(void)asset;
		(void)layer;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Calls EntityScript.DispatchNetworkEvent,
	         which builds the arguments and calls the right callback.
	 *********************************************************************/
	bool ScriptRuntime::DispatchNetworkEvent(ScriptInstanceHandle instance, int32_t kind, int32_t peer, int32_t code,
	                                         int32_t serial, const std::string& text)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (!owned->info.entityOwned || !owned->started || owned->info.state != ScriptInstanceState::Running)
			return true;
		const auto object = data.objects.find(owned->object.value);
		if (object == data.objects.end())
			return true;

		MonoMethod* const dispatch =
		    FindListener(data.networkListeners, object->second.type, "DispatchNetworkEvent", 5,
		                 {{"OnNetworkStarted", 0}, {"OnNetworkStopped", 1}, {"OnPeerJoined", 1},
		                  {"OnPeerReady", 1}, {"OnPeerLeft", 1}, {"OnNetworkCommand", 3}, {"OnNetworkEvent", 2},
		                  {"OnNetVarChanged", 1}, {"OnNetworkSceneLoading", 0}, {"OnAllPeersReady", 0},
		                  {"OnOwnershipChanged", 2}, {"OnNetDataChanged", 0}});
		if (!dispatch)
			return true; // nothing to call

		const std::vector<ScriptValue> arguments{kind, peer, code, serial, text};
		std::string failure;
		if (!data.Callback(*owned, dispatch, "network callback", arguments, failure))
		{
			// Same as an OnUpdate that throws: the script faults and is cleaned up.
			owned->info.state = ScriptInstanceState::Faulted;
			std::string cleanup;
			if (!data.Dispose(*owned, cleanup))
				failure += "\nCleanup also failed: " + cleanup;
			owned->info.lastError = failure;
			return data.Fail(failure);
		}
		data.error.clear();
		return true;
#else
		(void)instance;
		(void)kind;
		(void)peer;
		(void)code;
		(void)serial;
		(void)text;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h.
	 *********************************************************************/
#if CRUCIBLE_WITH_MONO
	namespace
	{
		/*********************************************************************
		 \brief  May the Inspector show this method as a button? Marked with
		         `attribute` (EditorButtonAttribute), public, not static or
		         abstract, no parameters, returns void.
		 *********************************************************************/
		bool IsEditorButton(MonoMethod* method, MonoClass* attribute)
		{
			const auto flags = mono_method_get_flags(method, nullptr);
			if ((flags & MONO_METHOD_ATTR_ACCESS_MASK) != MONO_METHOD_ATTR_PUBLIC || (flags & MONO_METHOD_ATTR_STATIC) ||
			    (flags & MONO_METHOD_ATTR_ABSTRACT))
				return false;
			auto* signature = mono_method_signature(method);
			if (!signature || mono_signature_get_param_count(signature) != 0 ||
			    mono_type_get_type(mono_signature_get_return_type(signature)) != MONO_TYPE_VOID)
				return false;
			MonoCustomAttrInfo* attributes = mono_custom_attrs_from_method(method);
			if (!attributes)
				return false;
			const bool marked = mono_custom_attrs_has_attr(attributes, attribute) != 0;
			mono_custom_attrs_free(attributes);
			return marked;
		}
	}
#endif

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Walks the class and its bases up to
	         EntityScript; an override hides the base method of the same name.
	 *********************************************************************/
	bool ScriptRuntime::GetEditorButtons(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                     const std::string& name, std::vector<std::string>& methods)
	{
		methods.clear();
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptAssemblyHandle core;
		if (!LoadAssembly("Managed/Crucible.ScriptCore.dll", core))
			return false;
		auto* framework = data.GetAssembly(core);
		auto* attribute = framework ? data.GetClass(*framework, "Crucible", "EditorButtonAttribute") : nullptr;
		if (!attribute)
			return data.Fail("EditorButtonAttribute is unavailable; rebuild ScriptCore");
		auto* loaded = data.GetAssembly(assembly);
		auto* type = loaded ? data.GetClass(*loaded, nameSpace, name) : nullptr;
		if (!type)
			return false;
		for (auto* klass = type; klass; klass = mono_class_get_parent(klass))
		{
			if (std::strcmp(mono_class_get_name(klass), "EntityScript") == 0 &&
			    std::strcmp(mono_class_get_namespace(klass), "Crucible") == 0)
				break; // the engine's base class has no buttons
			void* iterator = nullptr;
			while (auto* method = mono_class_get_methods(klass, &iterator))
			{
				if (!IsEditorButton(method, attribute))
					continue;
				std::string methodName = mono_method_get_name(method);
				if (std::find(methods.begin(), methods.end(), methodName) == methods.end())
					methods.push_back(std::move(methodName));
			}
		}
		data.error.clear();
		return true;
#else
		(void)assembly;
		(void)nameSpace;
		(void)name;
		return false;
#endif
	}

#if CRUCIBLE_WITH_MONO
	namespace
	{
		// Members of an attribute object (InspectorAttributes.cs keeps them as public readonly fields).
		MonoClassField* AttributeMember(MonoObject* attribute, const char* member)
		{
			return attribute ? mono_class_get_field_from_name(mono_object_get_class(attribute), member) : nullptr;
		}

		std::string AttributeString(MonoObject* attribute, const char* member)
		{
			MonoClassField* field = AttributeMember(attribute, member);
			MonoString* text = nullptr;
			if (field)
				mono_field_get_value(attribute, field, &text);
			if (!text)
				return {};
			char* utf8 = mono_string_to_utf8(text);
			std::string result = utf8 ? utf8 : "";
			mono_free(utf8);
			return result;
		}

		template <typename T>
		T AttributeNumber(MonoObject* attribute, const char* member)
		{
			MonoClassField* field = AttributeMember(attribute, member);
			T value{};
			if (field)
				mono_field_get_value(attribute, field, &value);
			return value;
		}

		std::vector<int32_t> AttributeInts(MonoObject* attribute, const char* member)
		{
			MonoClassField* field = AttributeMember(attribute, member);
			MonoArray* array = nullptr;
			if (field)
				mono_field_get_value(attribute, field, &array);
			std::vector<int32_t> values;
			if (array)
				for (uintptr_t i = 0, count = mono_array_length(array); i < count; ++i)
					values.push_back(mono_array_get(array, int32_t, i));
			return values;
		}

		// The attribute of class `type` in `attributes` (created by Mono), or null.
		MonoObject* FindAttribute(MonoCustomAttrInfo* attributes, MonoClass* type)
		{
			if (!attributes || !type || !mono_custom_attrs_has_attr(attributes, type))
				return nullptr;
			return mono_custom_attrs_get_attr(attributes, type);
		}
	}
#endif

	/*********************************************************************
	 \brief  See ScriptRuntime.h.
	 *********************************************************************/
	bool ScriptRuntime::GetClassUi(ScriptAssemblyHandle assembly, const std::string& fullName, ScriptClassUi& ui)
	{
		ui = ScriptClassUi{};
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptAssemblyHandle core;
		if (!LoadAssembly("Managed/Crucible.ScriptCore.dll", core))
			return false;
		auto* framework = data.GetAssembly(core);
		if (!framework)
			return false;
		const auto dot = fullName.rfind('.');
		const std::string nameSpace = dot == std::string::npos ? std::string() : fullName.substr(0, dot);
		const std::string name = dot == std::string::npos ? fullName : fullName.substr(dot + 1);
		MonoClass* type = nullptr;
		for (ScriptAssemblyHandle handle : {assembly, core})
			if (auto* loaded = handle ? data.GetAssembly(handle) : nullptr)
				if ((type = mono_class_from_name(loaded->image, nameSpace.c_str(), name.c_str())) != nullptr)
					break;
		if (!type)
			return data.Fail("No class called " + fullName);

		const auto attribute = [&](const char* className) { return data.GetClass(*framework, "Crucible", className); };
		MonoClass* header = attribute("HeaderAttribute");
		MonoClass* tooltip = attribute("TooltipAttribute");
		MonoClass* section = attribute("SectionAttribute");
		MonoClass* endSection = attribute("EndSectionAttribute");
		MonoClass* tabs = attribute("SectionTabsAttribute");
		MonoClass* showIf = attribute("ShowIfAttribute");
		MonoClass* hideIf = attribute("HideIfAttribute");
		MonoClass* range = attribute("RangeAttribute");
		MonoClass* minimum = attribute("MinAttribute");
		MonoClass* stepper = attribute("StepperAttribute");
		MonoClass* inlined = attribute("InlineAttribute");
		MonoClass* pickFrom = attribute("PickFromAttribute");
		MonoClass* flatten = attribute("FlattenAttribute");
		if (!header || !section || !showIf)
			return data.Fail("The Inspector attributes are unavailable; rebuild ScriptCore");

		// An abstract [Serializable] class: the subclasses a field of it can hold.
		ui.isAbstract = (mono_class_get_flags(type) & MONO_TYPE_ATTR_ABSTRACT) != 0;
		if (ui.isAbstract)
			for (ScriptAssemblyHandle handle : {assembly, core})
			{
				auto* loaded = handle ? data.GetAssembly(handle) : nullptr;
				if (!loaded || !loaded->image)
					continue;
				const int rows = mono_image_get_table_rows(loaded->image, MONO_TABLE_TYPEDEF);
				for (int row = 1; row <= rows; ++row)
				{
					MonoClass* candidate = mono_class_get(loaded->image, MONO_TOKEN_TYPE_DEF | static_cast<uint32_t>(row));
					if (!candidate || candidate == type || !mono_class_is_subclass_of(candidate, type, false))
						continue;
					const auto flags = mono_class_get_flags(candidate);
					if ((flags & MONO_TYPE_ATTR_ABSTRACT) || !(flags & MONO_TYPE_ATTR_SERIALIZABLE) || !DefaultConstructor(candidate))
						continue;
					std::string subclass = FullClassName(candidate);
					if (std::find(ui.subclasses.begin(), ui.subclasses.end(), subclass) == ui.subclasses.end())
						ui.subclasses.push_back(std::move(subclass));
				}
			}
		std::sort(ui.subclasses.begin(), ui.subclasses.end());

		ManagedCallScope scope;   // attribute constructors run (ShowIf converts its values)
		if (MonoCustomAttrInfo* own = mono_custom_attrs_from_class(type))
		{
			ui.sectionTabs = FindAttribute(own, tabs) != nullptr;
			ui.inlineRows = FindAttribute(own, inlined) != nullptr;
			mono_custom_attrs_free(own);
		}
		for (const auto& entry : InspectableFields(type))
		{
			MonoCustomAttrInfo* attributes = mono_custom_attrs_from_field(mono_field_get_parent(entry.field), entry.field);
			if (!attributes)
				continue;
			ScriptFieldUi field;
			field.name = entry.value.name;
			bool any = false;
			if (MonoObject* found = FindAttribute(attributes, header)) { field.header = AttributeString(found, "Text"); any = true; }
			if (MonoObject* found = FindAttribute(attributes, tooltip)) { field.tooltip = AttributeString(found, "Text"); any = true; }
			if (MonoObject* found = FindAttribute(attributes, section)) { field.section = AttributeString(found, "Title"); any = true; }
			if (FindAttribute(attributes, endSection)) { field.endSection = true; any = true; }
			MonoObject* shown = FindAttribute(attributes, showIf);
			MonoObject* hidden = shown ? nullptr : FindAttribute(attributes, hideIf);
			if (MonoObject* found = shown ? shown : hidden)
			{
				field.showIf = AttributeString(found, "Field");
				field.showIfValues = AttributeInts(found, "Values");
				field.hideIf = hidden != nullptr;
				any = true;
			}
			if (MonoObject* found = FindAttribute(attributes, range))
			{
				field.hasRange = true;
				field.rangeMin = AttributeNumber<float>(found, "Min");
				field.rangeMax = AttributeNumber<float>(found, "Max");
				any = true;
			}
			if (MonoObject* found = FindAttribute(attributes, minimum)) { field.hasMin = true; field.min = AttributeNumber<float>(found, "Value"); any = true; }
			if (MonoObject* found = FindAttribute(attributes, stepper))
			{
				field.stepSmall = AttributeNumber<int32_t>(found, "Small");
				field.stepBig = AttributeNumber<int32_t>(found, "Big");
				any = true;
			}
			if (FindAttribute(attributes, inlined)) { field.inlineRows = true; any = true; }
			if (FindAttribute(attributes, flatten)) { field.flatten = true; any = true; }
			if (MonoObject* found = FindAttribute(attributes, pickFrom))
			{
				field.pickFrom = AttributeString(found, "List");
				field.pickName = AttributeString(found, "NameField");
				any = true;
			}
			mono_custom_attrs_free(attributes);
			if (any)
				ui.fields.push_back(std::move(field));
		}
		data.error.clear();
		return true;
#else
		(void)assembly;
		(void)fullName;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. The temporary script is a deferred entity
	         instance, exactly what EntityScriptSystem builds at Play before
	         OnCreate, so the method sees the same fields and entity.
	 *********************************************************************/
	bool ScriptRuntime::RunEditorButton(ScriptAssemblyHandle assembly, const std::string& nameSpace, const std::string& name,
	                                    uint32_t index, uint32_t generation, const std::vector<ScriptFieldValue>& fields,
	                                    const std::string& method)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		if (ScriptBindings::EntityContext::InPlaySession())
			return data.Fail("Editor buttons run outside Play only");
		std::vector<std::string> buttons;
		if (!GetEditorButtons(assembly, nameSpace, name, buttons))
			return false;
		if (std::find(buttons.begin(), buttons.end(), method) == buttons.end())
			return data.Fail(name + "." + method + " is not a public void [EditorButton] method with no parameters");

		// While it runs, entity bindings accept this entity and the ones it finds.
		ScriptBindings::EntityContext::EditorCallScope scope;
		ScriptInstanceHandle instance;
		if (!CreateEntityInstance(assembly, nameSpace, name, index, generation, instance, fields, true))
			return false;

		std::string failure;
		const auto* owned = data.GetInstance(instance);
		const auto found = owned ? data.objects.find(owned->object.value) : data.objects.end();
		if (found == data.objects.end())
			failure = "The temporary " + name + " was released before " + method + " ran";
		else
		{
			std::string lookup;
			auto* callable = FindMethod(found->second.type, method, false, {}, lookup);
			auto* target = callable ? mono_gchandle_get_target(found->second.handle) : nullptr;
			ScriptValue result;
			std::string call;
			if (!callable)
				failure = lookup;
			else if (!target)
				failure = "Managed object was released";
			else if (!CallManaged(data.Domain(), callable, target, {}, result, call))
				failure = name + "." + method + ": " + call;
		}
		DestroyInstance(instance); // never started: released without OnDestroy
		if (!failure.empty())
			return data.Fail(failure);
		data.error.clear();
		return true;
#else
		(void)assembly;
		(void)nameSpace;
		(void)name;
		(void)index;
		(void)generation;
		(void)fields;
		(void)method;
		return false;
#endif
	}

	bool ScriptRuntime::GetInstanceGcHandle(ScriptInstanceHandle instance, uint32_t& handle)
	{
		handle = 0;
		auto& data = *m_impl;
#if CRUCIBLE_WITH_MONO
		// Not Ready(): this is called FROM C# (Entity.GetComponent<SomeScript>()), where
		// Ready() refuses everything to stop re-entry. It only reads two maps - no managed
		// code runs and nothing changes - so being inside a C# call is fine. Still require
		// the running host and its own thread.
		if (data.state != ScriptRuntimeState::Running || data.ownerThread != std::this_thread::get_id())
			return false;
		const auto found = data.instances.find(instance.value); // no Fail(): a miss is normal here
		if (found == data.instances.end() || !found->second.object ||
		    found->second.info.state == ScriptInstanceState::Faulted)
			return false;
		const auto object = data.objects.find(found->second.object.value);
		if (object == data.objects.end())
			return false;
		handle = object->second.handle;
		return handle != 0;
#else
		(void)instance;
		(void)data;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Results are cached per class. Classes with no
	         inspectable fields never get a temporary object.
	 *********************************************************************/
	bool ScriptRuntime::GetEntityFieldDefaults(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                           const std::string& name, std::vector<ScriptFieldValue>& fields)
	{
		return FieldDefaults(assembly, nameSpace, name, "EntityScript", fields);
	}

	bool ScriptRuntime::GetDataAssetFieldDefaults(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                              const std::string& name, std::vector<ScriptFieldValue>& fields)
	{
		return FieldDefaults(assembly, nameSpace, name, "ScriptableObject", fields);
	}

	bool ScriptRuntime::GetElementDefault(ScriptAssemblyHandle assembly, const std::string& tag, ScriptFieldValue& element)
	{
		element = ScriptFieldValue{};
		if (!ParseScriptElementTag(tag, element.type, element.componentType))
			return m_impl->Fail("Not a field type: " + tag);
		if (element.type != ScriptFieldType::Struct)
			return true;
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptAssemblyHandle core;
		LoadAssembly("Managed/Crucible.ScriptCore.dll", core);
		const auto dot = element.componentType.rfind('.');
		const std::string nameSpace = dot == std::string::npos ? std::string() : element.componentType.substr(0, dot);
		const std::string name = dot == std::string::npos ? element.componentType : element.componentType.substr(dot + 1);
		MonoClass* klass = nullptr;
		for (ScriptAssemblyHandle handle : {assembly, core})
			if (auto* loaded = handle ? data.GetAssembly(handle) : nullptr)
				if ((klass = mono_class_from_name(loaded->image, nameSpace.c_str(), name.c_str())) != nullptr)
					break;
		if (!klass)
			return data.Fail("No class called " + element.componentType);
		GcRoot object(mono_object_new(data.Domain(), klass));
		if (!object.Get())
			return data.Fail("Could not create a " + element.componentType);
		if (!mono_class_is_valuetype(klass))
		{
			MonoMethod* constructor = DefaultConstructor(klass);
			if (!constructor)
				return data.Fail(element.componentType + " needs a public no-argument constructor");
			ManagedCallScope scope;
			MonoObject* exception = nullptr;
			mono_runtime_invoke(constructor, object.Get(), nullptr, &exception);
			if (exception)
				return data.Fail(element.componentType + " constructor threw: " + ManagedException(exception));
		}
		std::string failure;
		if (!ReadFields(object.Get(), klass, element.elements, failure))
			return data.Fail(failure);
		return true;
#else
		(void)assembly;
		return false;
#endif
	}

	bool ScriptRuntime::IsSameOrSubclass(ScriptAssemblyHandle assembly, const std::string& fullName,
	                                     const std::string& baseFullName)
	{
		if (fullName == baseFullName)
			return true;
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptAssemblyHandle core;
		LoadAssembly("Managed/Crucible.ScriptCore.dll", core);
		const auto find = [&](const std::string& name) -> MonoClass*
		{
			const auto dot = name.rfind('.');
			const std::string nameSpace = dot == std::string::npos ? std::string() : name.substr(0, dot);
			const std::string className = dot == std::string::npos ? name : name.substr(dot + 1);
			for (ScriptAssemblyHandle handle : {assembly, core})
				if (auto* loaded = handle ? data.GetAssembly(handle) : nullptr)
					if (MonoClass* klass = mono_class_from_name(loaded->image, nameSpace.c_str(), className.c_str()))
						return klass;
			return nullptr;
		};
		MonoClass* klass = find(fullName);
		MonoClass* base = find(baseFullName);
		return klass && base && mono_class_is_subclass_of(klass, base, false);
#else
		(void)assembly;
		return false;
#endif
	}

	bool ScriptRuntime::GetEnumValues(ScriptAssemblyHandle assembly, const std::string& fullName,
	                                  std::vector<std::pair<std::string, int32_t>>& values)
	{
		values.clear();
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		const auto dot = fullName.rfind('.');
		const std::string nameSpace = dot == std::string::npos ? std::string() : fullName.substr(0, dot);
		const std::string name = dot == std::string::npos ? fullName : fullName.substr(dot + 1);
		ScriptAssemblyHandle core;
		MonoClass* klass = nullptr;
		for (ScriptAssemblyHandle handle : {assembly, core})
		{
			if (!handle && !LoadAssembly("Managed/Crucible.ScriptCore.dll", handle))
				continue;
			if (auto* loaded = data.GetAssembly(handle))
				klass = mono_class_from_name(loaded->image, nameSpace.c_str(), name.c_str());
			if (klass)
				break;
		}
		if (!klass || !mono_class_is_enum(klass))
			return data.Fail("No enum called " + fullName);
		MonoVTable* table = mono_class_vtable(data.Domain(), klass);
		void* iterator = nullptr;
		while (auto* field = mono_class_get_fields(klass, &iterator))
		{
			const auto flags = mono_field_get_flags(field);
			if (!(flags & MONO_FIELD_ATTR_STATIC) || !(flags & MONO_FIELD_ATTR_LITERAL) || !table)
				continue;
			int32_t number = 0;
			mono_field_static_get_value(table, field, &number);
			values.emplace_back(mono_field_get_name(field), number);
		}
		return true;
#else
		(void)assembly;
		(void)fullName;
		return false;
#endif
	}

	void ScriptRuntime::ClearDataAssets()
	{
#if CRUCIBLE_WITH_MONO
		if (m_impl->Ready())
			ForgetDataAssets();
#endif
	}

	bool ScriptRuntime::DiscoverDataAssetClasses(ScriptAssemblyHandle assembly, std::vector<ScriptClassInfo>& classes)
	{
		classes.clear();
		std::vector<ScriptClassInfo> candidates;
		ScriptAssemblyHandle core;
		if (!LoadAssembly("Managed/Crucible.ScriptCore.dll", core) || !DiscoverClasses(assembly, candidates))
			return false;
#if CRUCIBLE_WITH_MONO
		auto& data = *m_impl;
		auto* loaded = data.GetAssembly(assembly);
		if (!loaded)
			return false;
		for (const auto& candidate : candidates)
		{
			if (candidate.isAbstract || !candidate.hasPublicDefaultConstructor)
				continue;
			auto* type = data.GetClass(*loaded, candidate.nameSpace, candidate.name);
			if (!type)
				return false;
			if (IsDataAssetClass(type))
				classes.push_back(candidate);
		}
		return true;
#else
		return false;
#endif
	}

	bool ScriptRuntime::FieldDefaults(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                  const std::string& name, const char* baseClass,
	                                  std::vector<ScriptFieldValue>& fields)
	{
		fields.clear();
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptAssemblyHandle core;
		if (!LoadAssembly("Managed/Crucible.ScriptCore.dll", core))
			return false;
		auto* framework = data.GetAssembly(core);
		auto* loaded = data.GetAssembly(assembly);
		auto* base = framework ? data.GetClass(*framework, "Crucible", baseClass) : nullptr;
		auto* type = loaded ? data.GetClass(*loaded, nameSpace, name) : nullptr;
		if (!base || !type)
			return false;
		if (!mono_class_is_subclass_of(type, base, false))
			return data.Fail(std::string("Public fields require a class deriving from ") + baseClass);
		if (const auto found = data.fieldDefaults.find(type); found != data.fieldDefaults.end())
		{
			fields = found->second;
			return true;
		}
		if (InspectableFields(type).empty())
		{
			data.fieldDefaults.emplace(type, fields);
			return true;
		}
		ScriptObjectHandle object;
		if (!CreateObject(assembly, nameSpace, name, object))
			return false;
		bool success;
		std::string failure;
		try
		{
			const auto& entry = data.objects.at(object.value);
			success = ReadFields(mono_gchandle_get_target(entry.handle), type, fields, failure);
		}
		catch (...)
		{
			data.ReleaseObject(object);
			throw;
		}
		data.ReleaseObject(object); // inspection never invokes lifecycle callbacks
		if (!success)
			return data.Fail(failure);
		data.fieldDefaults.emplace(type, fields);
		return true;
#else
		(void)assembly;
		(void)nameSpace;
		(void)name;
		(void)baseClass;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Live values of an entity script's public fields.
	 *********************************************************************/
	bool ScriptRuntime::ReadEntityFields(ScriptInstanceHandle instance, std::vector<ScriptFieldValue>& fields)
	{
		fields.clear();
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		const auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (!owned->info.entityOwned || !owned->object)
			return data.Fail("Entity fields require a live entity-owned script instance");
		const auto found = data.objects.find(owned->object.value);
		if (found == data.objects.end())
			return data.Fail("Managed object was released");
		std::string failure;
		if (!ReadFields(mono_gchandle_get_target(found->second.handle), found->second.type, fields, failure))
			return data.Fail(failure);
		return true;
#else
		(void)instance;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Writes Inspector edits into a live entity script.
	 *********************************************************************/
	bool ScriptRuntime::SetEntityFields(ScriptInstanceHandle instance,
	                                    const std::vector<ScriptFieldValue>& fields)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		const auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (!owned->info.entityOwned || !owned->object)
			return data.Fail("Entity fields require a live entity-owned script instance");
		const auto found = data.objects.find(owned->object.value);
		if (found == data.objects.end())
			return data.Fail("Managed object was released");
		std::string failure;
		if (!WriteFields(data.Domain(), mono_gchandle_get_target(found->second.handle), found->second.type,
		                 fields, failure))
			return data.Fail(failure);
		return true;
#else
		(void)instance;
		(void)fields;
		return false;
#endif
	}

	// --- Bindings

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Hands each binding its engine object.
	 *********************************************************************/
	bool ScriptRuntime::ConnectEngine(const ScriptEngineConnection& engine)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetAnimator(engine.animator);
		ScriptBindings::SetWorld(engine.world, engine.play, engine.scenes, engine.assets);
		ScriptBindings::SetUserSettings(engine.userSettings);
		ScriptBindings::SetPhysics(engine.physics);
		ScriptBindings::SetRenderer(engine.renderer);
		ScriptBindings::SetParticleSystem(engine.particles);
		ScriptBindings::SetEvents(engine.events);
		ScriptBindings::SetCore(engine.core);
		ScriptBindings::SetResources(engine.resources);
		ScriptBindings::SetNetwork(engine.core, engine.events);
		return true;
#else
		(void)engine;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. ScriptBindings::ClearAll nulls every one.
	 *********************************************************************/
	bool ScriptRuntime::DisconnectEngine()
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::ClearAll();
		return true;
#else
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetAnimator.
	 *********************************************************************/
	bool ScriptRuntime::SetAnimatorBinding(IScriptAnimatorBinding* binding)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetAnimator(binding);
		return true;
#else
		(void)binding;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. DiscoverClasses, then keeps concrete classes with
	         a public no-argument constructor that inherit Crucible.EntityScript.
	 *********************************************************************/
	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetWorld.
	 *********************************************************************/
	bool ScriptRuntime::SetWorldBinding(World* world, PlayMode* play, SceneManager* scenes, AssetManager* assets)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetWorld(world, play, scenes, assets);
		return true;
#else
		(void)world;
		(void)play;
		(void)scenes;
		(void)assets;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetUserSettings.
	 *********************************************************************/
	bool ScriptRuntime::SetUserSettingsBinding(UserSettings* settings)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetUserSettings(settings);
		return true;
#else
		(void)settings;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetPhysics.
	 *********************************************************************/
	bool ScriptRuntime::SetPhysicsBinding(ECSPhysicsSystem* physics)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetPhysics(physics);
		return true;
#else
		(void)physics;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetRenderer.
	 *********************************************************************/
	bool ScriptRuntime::SetRendererBinding(const Renderer* renderer)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetRenderer(renderer);
		return true;
#else
		(void)renderer;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetParticleSystem.
	 *********************************************************************/
	bool ScriptRuntime::SetParticleSystemBinding(ParticleSystem* system)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetParticleSystem(system);
		return true;
#else
		(void)system;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetCore.
	 *********************************************************************/
	bool ScriptRuntime::SetCoreBinding(Core* core)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetCore(core);
		return true;
#else
		(void)core;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Forwards to ScriptBindings::SetEvents.
	 *********************************************************************/
	bool ScriptRuntime::SetEventsBinding(EventBuses* events)
	{
		if (!m_impl->Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		ScriptBindings::SetEvents(events);
		return true;
#else
		(void)events;
		return false;
#endif
	}

	bool ScriptRuntime::DiscoverEntityClasses(ScriptAssemblyHandle assembly,
	                                          std::vector<ScriptClassInfo>& classes)
	{
		classes.clear();
		std::vector<ScriptClassInfo> candidates;
		ScriptAssemblyHandle core;
		if (!LoadAssembly("Managed/Crucible.ScriptCore.dll", core) || !DiscoverClasses(assembly, candidates))
			return false;
#if CRUCIBLE_WITH_MONO
		auto& data = *m_impl;
		auto* loaded = data.GetAssembly(assembly);
		auto* framework = data.GetAssembly(core);
		auto* base = framework ? data.GetClass(*framework, "Crucible", "EntityScript") : nullptr;
		if (!base || !loaded)
			return false;
		std::vector<ScriptClassInfo> eligible;
		for (const auto& candidate : candidates)
		{
			if (candidate.isAbstract || !candidate.hasPublicDefaultConstructor)
				continue;
			auto* type = data.GetClass(*loaded, candidate.nameSpace, candidate.name);
			if (!type)
				return false;
			if (mono_class_is_subclass_of(type, base, false))
				eligible.push_back(candidate);
		}
		classes = std::move(eligible);
		return true;
#else
		return false;
#endif
	}

	/*********************************************************************
	 \brief  Shared by CreateInstance and both CreateEntityInstance overloads.
	         Steps are marked below.
	 *********************************************************************/
	bool ScriptRuntime::CreateInstanceImpl(ScriptAssemblyHandle assembly, const std::string& nameSpace,
	                                       const std::string& name, ScriptInstanceHandle& instance,
	                                       bool enabled, const uint32_t* entityIdentity,
	                                       const std::vector<ScriptFieldValue>* fields, bool deferOnCreate)
	{
		instance = {};
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		MonoClass* base = nullptr;
		MonoMethod* bind = nullptr;

		// Step 1 (entity scripts only): find EntityScript and its BindEntity method
		// in Crucible.ScriptCore.dll.
		if (entityIdentity)
		{
			ScriptAssemblyHandle core;
			if (!LoadAssembly("Managed/Crucible.ScriptCore.dll", core))
				return false;
			auto* framework = data.GetAssembly(core);
			base = framework ? data.GetClass(*framework, "Crucible", "EntityScript") : nullptr;
			if (!base)
				return false;
			bind = mono_class_get_method_from_name(base, "BindEntity", 2);
			if (!bind)
				return data.Fail("EntityScript.BindEntity is unavailable; rebuild ScriptCore");
		}

		// Step 2: find the user's class and check it is the right kind.
		auto* loaded = data.GetAssembly(assembly);
		if (!loaded)
			return false;
		auto* type = data.GetClass(*loaded, nameSpace, name);
		if (!type)
			return false;
		if (base && !mono_class_is_subclass_of(type, base, false))
			return data.Fail("Entity scripts must inherit Crucible.EntityScript: " + name);
		if (!entityIdentity)
		{
			for (auto* parent = type; parent; parent = mono_class_get_parent(parent))
			{
				if (std::strcmp(mono_class_get_name(parent), "EntityScript") == 0 &&
				    std::strcmp(mono_class_get_namespace(parent), "Crucible") == 0)
					return data.Fail(
					    "EntityScript classes require a Script component or CreateEntityInstance; they cannot run as standalone instances");
			}
		}

		// Step 3: find all three callbacks BEFORE constructing, so a bad signature
		// fails without running any user code.
		std::string failure;
		auto* create = LifecycleMethod(data.Domain(), type, "OnCreate", {}, failure);
		if (!create)
			return data.Fail(name + ": " + failure);
		auto* update = LifecycleMethod(data.Domain(), type, "OnUpdate", {0.0f}, failure);
		if (!update)
			return data.Fail(name + ": " + failure);
		auto* destroy = LifecycleMethod(data.Domain(), type, "OnDestroy", {}, failure);
		if (!destroy)
			return data.Fail(name + ": " + failure);

		// Step 4: construct the object (runs the C# constructor).
		ScriptObjectHandle object;
		if (!CreateObject(assembly, nameSpace, name, object))
			return false;

		// Step 5 (entity scripts only): tell the script which entity it belongs to.
		if (entityIdentity)
		{
			ScriptValue result;
			auto* target = mono_gchandle_get_target(data.objects.at(object.value).handle);
			const std::vector<ScriptValue> identity{std::bit_cast<int32_t>(entityIdentity[0]),
			                                        std::bit_cast<int32_t>(entityIdentity[1])};
			if (!CallManaged(data.Domain(), bind, target, identity, result, failure))
			{
				data.ReleaseObject(object);
				return data.Fail("Binding entity: " + failure);
			}
		}

		// Step 6: apply saved Inspector field values.
		if (fields)
		{
			const auto& entry = data.objects.at(object.value);
			try
			{
				if (!WriteFields(data.Domain(), mono_gchandle_get_target(entry.handle), entry.type, *fields,
				                 failure))
				{
					data.ReleaseObject(object);
					return data.Fail(failure);
				}
			}
			catch (...)
			{
				data.ReleaseObject(object);
				throw;
			}
		}

		// Step 7: record the instance.
		const uint64_t id = data.nextInstance++;
		Impl::Instance* owned = nullptr;
		try
		{
			auto [found, inserted] = data.instances.emplace(
			    id, Impl::Instance{{{id},
			                        assembly,
			                        nameSpace,
			                        name,
			                        enabled ? ScriptInstanceState::Running : ScriptInstanceState::Disabled},
			                       object,
			                       create,
			                       update,
			                       destroy,
			                       mono_method_get_unmanaged_thunk(update)});
			(void)inserted;
			owned = &found->second;
		}
		catch (...)
		{
			data.ReleaseObject(object);
			throw;
		}
		if (entityIdentity)
		{
			owned->info.entityOwned = true;
			owned->info.entityIndex = entityIdentity[0];
			owned->info.entityGeneration = entityIdentity[1];
		}

		// Step 8: OnCreate, unless the caller starts it later (StartEntityInstance).
		// If it throws, try OnDestroy once and drop the instance.
		if (deferOnCreate)
		{
			owned->started = false;
			instance.value = id;
			data.error.clear();
			CRU_INFO("[Scripting] Created lifecycle instance {} (OnCreate deferred)", data.Label(*owned));
			return true;
		}
		if (!data.Callback(*owned, create, "OnCreate", {}, failure))
		{
			std::string cleanup;
			if (!data.Dispose(*owned, cleanup))
				failure += "\nCleanup also failed: " + cleanup;
			data.instances.erase(id);
			return data.Fail(failure);
		}
		instance.value = id;
		data.error.clear();
		CRU_INFO("[Scripting] Created lifecycle instance {}", data.Label(*owned));
		return true;
#else
		(void)assembly;
		(void)nameSpace;
		(void)name;
		(void)enabled;
		(void)entityIdentity;
		(void)fields;
		(void)deferOnCreate;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Only switches between Running and Disabled.
	 *********************************************************************/
	bool ScriptRuntime::SetInstanceEnabled(ScriptInstanceHandle instance, bool enabled)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (owned->info.state == ScriptInstanceState::Faulted)
			return data.Fail("Faulted instances must be destroyed and recreated");
		owned->info.state = enabled ? ScriptInstanceState::Running : ScriptInstanceState::Disabled;
		return true;
#else
		(void)instance;
		(void)enabled;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h.
	 *********************************************************************/
	bool ScriptRuntime::GetInstanceInfo(ScriptInstanceHandle instance, ScriptInstanceInfo& info)
	{
		info = {};
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		const auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		info = owned->info;
		return true;
#else
		(void)instance;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h.
	 *********************************************************************/
	bool ScriptRuntime::ListInstances(std::vector<ScriptInstanceInfo>& instances)
	{
		instances.clear();
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		for (const auto& [id, instance] : data.instances)
		{
			(void)id;
			instances.push_back(instance.info);
		}
		return true;
#else
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Called by Core once per frame; skips entity scripts.
	 *********************************************************************/
	bool ScriptRuntime::UpdateInstances(float deltaTime)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
		if (!std::isfinite(deltaTime) || deltaTime < 0)
			return data.Fail("Script delta time must be finite and nonnegative");
#if CRUCIBLE_WITH_MONO
		std::string firstError;
		for (auto& [id, instance] : data.instances)
		{
			(void)id;
			if (instance.info.entityOwned)
				continue;
			if (!data.Step(instance, deltaTime) && firstError.empty())
				firstError = data.error;
		}
		data.error = std::move(firstError);
		return data.error.empty();
#else
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Called by EntityScriptSystem for each entity script.
	 *********************************************************************/
	bool ScriptRuntime::UpdateEntityInstance(ScriptInstanceHandle instance, float deltaTime)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
		if (!std::isfinite(deltaTime) || deltaTime < 0)
			return data.Fail("Script delta time must be finite and nonnegative");
#if CRUCIBLE_WITH_MONO
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		if (!owned->info.entityOwned)
			return data.Fail("Entity update requires an entity-owned instance");
		if (!owned->started)
			return data.Fail("Entity script was not started; call StartEntityInstance first");
		return data.Step(*owned, deltaTime);
#else
		(void)instance;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. An empty handle is accepted and does nothing.
	 *********************************************************************/
	bool ScriptRuntime::DestroyInstance(ScriptInstanceHandle& instance)
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		if (!instance)
			return true;
		auto* owned = data.GetInstance(instance);
		if (!owned)
			return false;
		std::string failure;
		const bool success = data.Dispose(*owned, failure);
		CRU_INFO("[Scripting] Destroyed lifecycle instance {} after {} updates", data.Label(*owned),
		         owned->info.updateCount);
		data.instances.erase(instance.value);
		instance = {};
		if (success)
			data.error.clear();
		return success || data.Fail(failure);
#else
		(void)instance;
		return false;
#endif
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h.
	 *********************************************************************/
	bool ScriptRuntime::DestroyAllInstances()
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		return data.StopInstances();
#else
		return false;
#endif
	}

	// --- Config-driven startup

	/*********************************************************************
	 \brief  See ScriptRuntime.h. On failure, destroys the instances created by
	         this call (newest first) and reports the error.
	 *********************************************************************/
	bool ScriptRuntime::CreateConfiguredInstances(const ScriptingConfig& config)
	{
		if (!config.enabled || config.instances.empty())
			return true;
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		data.configured = config; // ReloadScripts recreates these
#endif
		std::vector<ScriptInstanceHandle> created;
		for (const auto& definition : config.instances)
		{
			ScriptAssemblyHandle assembly;
			ScriptInstanceHandle instance;
			if (!LoadAssembly(definition.assembly, assembly) ||
			    !CreateInstance(assembly, definition.nameSpace, definition.className, instance,
			                    definition.enabled))
			{
				std::string failure =
				    "Creating configured script '" + definition.className + "': " + data.error;
				for (auto it = created.rbegin(); it != created.rend(); ++it)
				{
					if (!DestroyInstance(*it))
						failure += "\nRollback cleanup failed: " + data.error;
				}
				return data.Fail(failure);
			}
			created.push_back(instance);
		}
		return true;
	}

	/*********************************************************************
	 \brief  See ScriptRuntime.h. All startup settings empty = nothing to do.
	         Static: calls the method directly. Instance: creates an object,
	         calls the method, then destroys the object. Logs the return value.
	 *********************************************************************/
	// --- Reload

	/*********************************************************************
	 \brief  See ScriptRuntime.h. Steps are marked below.
	 *********************************************************************/
	bool ScriptRuntime::ReloadScripts()
	{
		auto& data = *m_impl;
		if (!data.Ready())
			return false;
#if CRUCIBLE_WITH_MONO
		if (!data.scripts)
			return data.Fail("Script reload requires a script domain");

		// Step 1: only between Play sessions. Entity scripts exist only during Play;
		// their live state would be lost, so refuse rather than destroy it.
		for (const auto& [id, instance] : data.instances)
		{
			(void)id;
			if (instance.info.entityOwned && instance.object)
				return data.Fail("Stop Play before reloading scripts: entity scripts are still running");
		}

		// Step 2: OnDestroy on every remaining (standalone) instance.
		std::string problems;
		try
		{
			if (!data.StopInstances())
				problems = data.error;
		}
		catch (...)
		{
			problems = "Native failure while disposing script instances";
		}

		// Step 3: drop every handle and cached Mono pointer into the old domain.
		// Handles callers still hold (assembly, object, instance) become stale.
		data.ReleaseManaged();

		// Step 4: unload the old domain. If Mono refuses, the old one is left behind
		// (leaked) and a new one is created anyway, so editing can continue.
		std::string unloadError;
		if (!data.UnloadScriptDomain(unloadError))
			problems += (problems.empty() ? "" : "\n") +
			            ("Old scripts could not be unloaded (restart the Editor if they misbehave): " + unloadError);

		// Step 5: a fresh domain. The next LoadAssembly reads the DLLs from disk again.
		std::string domainError;
		if (!data.CreateScriptDomain(domainError))
		{
			data.scripts = nullptr;
			data.state = ScriptRuntimeState::Failed;
			return data.Fail("Script reload failed: " + domainError);
		}
		++data.reloadCount;

		// Step 6: recreate the configured standalone instances from the new DLLs.
		if (data.configured && !CreateConfiguredInstances(*data.configured))
			problems += (problems.empty() ? "" : "\n") + data.error;

		if (!problems.empty())
			return data.Fail("Scripts reloaded with problems: " + problems);
		data.error.clear();
		CRU_INFO("[Scripting] Scripts reloaded (reload #{})", data.reloadCount);
		return true;
#else
		return false;
#endif
	}

	uint64_t ScriptRuntime::ReloadCount() const noexcept
	{
#if CRUCIBLE_WITH_MONO
		return m_impl->reloadCount;
#else
		return 0;
#endif
	}

	bool ScriptRuntime::RunStartupEntry(const ScriptingConfig& config)
	{
		if (!config.enabled)
			return true;
		if (config.startupAssembly.empty() && config.startupNamespace.empty() &&
		    config.startupClass.empty() && config.startupMethod.empty())
			return true;
		if (config.startupAssembly.empty() || config.startupClass.empty() || config.startupMethod.empty())
			return m_impl->Fail("Startup entry requires assembly, class and method (namespace may be empty)");
		ScriptAssemblyHandle assembly;
		if (!LoadAssembly(config.startupAssembly, assembly))
			return false;
		ScriptValue result;
		bool success;
		if (config.startupStatic)
			success = InvokeStatic(assembly, config.startupNamespace, config.startupClass,
			                       config.startupMethod, {}, result);
		else
		{
			ScriptObjectHandle object;
			if (!CreateObject(assembly, config.startupNamespace, config.startupClass, object))
				return false;
			success = Invoke(object, config.startupMethod, {}, result);
			const auto error = m_impl->error;
			DestroyObject(object);
			if (!success)
				m_impl->error = error;
		}
		if (!success)
			return false;
		const auto text = std::visit(
		    [](const auto& value) -> std::string
		    {
			    using T = std::decay_t<decltype(value)>;
			    if constexpr (std::is_same_v<T, std::monostate>)
				    return "void";
			    else if constexpr (std::is_same_v<T, std::nullptr_t>)
				    return "null";
			    else if constexpr (std::is_same_v<T, std::string>)
				    return value;
			    else if constexpr (std::is_same_v<T, bool>)
				    return value ? "true" : "false";
			    else
				    return std::to_string(value);
		    },
		    result);
		CRU_INFO("[Scripting] Startup {}.{} returned: {}", config.startupClass, config.startupMethod, text);
		return true;
	}
}

#if CRUCIBLE_WITH_MONO
// ==========================================================================
// C# ScriptableObject.Load / LoadAll / Name (ManagedScripts/Runtime/ScriptableObject.cs).
// Here rather than in Bindings/ because they share the data asset cache above.
// ==========================================================================
namespace Crucible::ScriptBindings
{
	namespace
	{
		/*********************************************************************
		 \brief  The class a C# System.Type names, or nullptr.
		 *********************************************************************/
		MonoClass* ClassOfType(MonoReflectionType* type)
		{
			MonoType* managed = type ? mono_reflection_type_get_type(type) : nullptr;
			return managed ? mono_class_from_mono_type(managed) : nullptr;
		}

		/*********************************************************************
		 \brief  ScriptableObject.LoadPathInternal: the data asset at a path in
		         Assets ("Data/Parts/Rifle.asset"), or null.
		 *********************************************************************/
		MonoObject* ManagedDataAssetLoadPath(MonoString* path, MonoReflectionType* type) noexcept
		{
			try
			{
				AssetManager* assets = EntityContext::GetAssets();
				MonoClass* wanted = ClassOfType(type);
				std::string virtualPath;
				if (!assets || !wanted || !path || !FromManagedString(path, virtualPath))
					return nullptr;
				const AssetEntry* entry = assets->Find(virtualPath);
				if (!entry || entry->type != AssetType::DataAsset)
				{
					CRU_USER_WARN("[Script] ScriptableObject.Load: no data asset at '{}'", virtualPath);
					return nullptr;
				}
				std::string failure;
				MonoObject* object = LoadDataAsset(mono_domain_get(), wanted, entry->guid.m_Value, failure);
				if (!object)
					CRU_USER_WARN("[Script] ScriptableObject.Load: {}", failure);
				return object;
			}
			catch (...)
			{
				return nullptr;
			}
		}

		/*********************************************************************
		 \brief  ScriptableObject.LoadAllInternal: every data asset whose class
		         is `type` or derives from it, ordered by path, as an object[].
		         Files of other classes are skipped quietly; a matching file
		         that fails to load is warned about and left out.
		 *********************************************************************/
		MonoArray* ManagedDataAssetLoadAll(MonoReflectionType* type) noexcept
		{
			try
			{
				AssetManager* assets = EntityContext::GetAssets();
				MonoClass* wanted = ClassOfType(type);
				if (!assets || !wanted)
					return nullptr;
				std::vector<const AssetEntry*> files;
				for (const AssetEntry& entry : assets->GetAll())
					if (entry.type == AssetType::DataAsset)
						files.push_back(&entry);
				std::sort(files.begin(), files.end(),
				          [](const AssetEntry* a, const AssetEntry* b) { return a->virtualPath < b->virtualPath; });

				MonoDomain* domain = mono_domain_get();
				std::vector<GcRoot> found;
				for (const AssetEntry* entry : files)
				{
					DataAssetFile file;
					std::string failure;
					if (!ReadDataAssetFile(*entry, file, failure))
					{
						CRU_USER_WARN("[Script] ScriptableObject.LoadAll: {}", failure);
						continue;
					}
					MonoClass* klass = mono_class_from_name(mono_class_get_image(wanted), file.nameSpace.c_str(),
					                                        file.className.c_str());
					if (!klass || (klass != wanted && !mono_class_is_subclass_of(klass, wanted, false)))
						continue; // another kind of data asset
					if (MonoObject* object = LoadDataAsset(domain, wanted, entry->guid.m_Value, failure))
						found.emplace_back(object);
					else
						CRU_USER_WARN("[Script] ScriptableObject.LoadAll: {}", failure);
				}
				MonoArray* result = mono_array_new(domain, mono_get_object_class(), found.size());
				if (!result)
					return nullptr;
				for (std::size_t i = 0; i < found.size(); ++i)
					mono_array_setref(result, i, found[i].Get());
				return result;
			}
			catch (...)
			{
				return nullptr;
			}
		}

		/*********************************************************************
		 \brief  ScriptableObject.Name: the file name without ".asset".
		 *********************************************************************/
		MonoString* ManagedDataAssetGetName(int32_t idLow, int32_t idHigh) noexcept
		{
			try
			{
				AssetManager* assets = EntityContext::GetAssets();
				const uint64_t id = (static_cast<uint64_t>(static_cast<uint32_t>(idHigh)) << 32) |
				                    static_cast<uint32_t>(idLow);
				const AssetEntry* entry = assets ? assets->FindByGuid(xresource::instance_guid{id}) : nullptr;
				std::wstring wide;
				if (!entry || !ToUtf16(std::filesystem::path(entry->virtualPath).stem().string(), wide))
					return nullptr;
				return mono_string_new_utf16(mono_domain_get(), reinterpret_cast<const mono_unichar2*>(wide.data()),
				                             static_cast<int32_t>(wide.size()));
			}
			catch (...)
			{
				return nullptr;
			}
		}
	}

	void RegisterDataAssetBindings()
	{
		mono_add_internal_call("Crucible.ScriptableObject::GetGenerationInternal",
		                       reinterpret_cast<const void*>(+[]() noexcept -> int32_t { return DataAssetGeneration(); }));
		mono_add_internal_call("Crucible.ScriptableObject::LoadPathInternal",
		                       reinterpret_cast<const void*>(ManagedDataAssetLoadPath));
		mono_add_internal_call("Crucible.ScriptableObject::LoadAllInternal",
		                       reinterpret_cast<const void*>(ManagedDataAssetLoadAll));
		mono_add_internal_call("Crucible.ScriptableObject::GetNameInternal",
		                       reinterpret_cast<const void*>(ManagedDataAssetGetName));
	}
}
#endif
