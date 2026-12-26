function(infiniframe_setup_embed_js target_name)
    get_filename_component(native_dir "${CMAKE_CURRENT_FUNCTION_LIST_DIR}/.." ABSOLUTE)
    get_filename_component(native_bridge_dir "${native_dir}/.." ABSOLUTE)
    get_filename_component(src_dir "${native_bridge_dir}/.." ABSOLUTE)

    get_filename_component(repository_root "${src_dir}/.." ABSOLUTE)
    set(default_js_project_dir "${src_dir}/InfiniFrame.Js")
    set(INFINIFRAME_JS_PROJECT_DIR "${default_js_project_dir}" CACHE PATH "Path to InfiniFrame JS project")
    set(js_project_dir "${INFINIFRAME_JS_PROJECT_DIR}")

    if (NOT EXISTS "${js_project_dir}/package.json")
        message(FATAL_ERROR
                "INFINIFRAME_JS_PROJECT_DIR must point to the InfiniFrame.Js project directory "
                "containing package.json. Current value: ${js_project_dir}. "
                "Default value: ${default_js_project_dir}. If this was cached incorrectly, clear the "
                "CMake build directory or reconfigure with -DINFINIFRAME_JS_PROJECT_DIR=${default_js_project_dir}."
        )
    endif ()

    set(js_input "${js_project_dir}/wwwroot/InfiniFrame.js")

    # Generated files belong to the build tree. Keeping them out of the source
    # tree avoids checkout churn and lets parallel configurations coexist.
    set(embed_dir "${CMAKE_CURRENT_BINARY_DIR}/generated/InfiniFrameJs")
    set(header_output "${embed_dir}/InfiniFrameJs.h")
    set(source_output "${embed_dir}/InfiniFrameJs.cpp")

    # Ensure output directory exists
    file(MAKE_DIRECTORY "${embed_dir}")

    # Locate node (used by scripts/js-buildfrontend.mjs)
    find_program(NODE_EXECUTABLE NAMES node REQUIRED)

    set(frontend_build_script "${repository_root}/scripts/js-buildfrontend.mjs")
    set(js_stamp_file "${js_project_dir}/obj/frontend-build.stamp")

    # Track TS sources
    file(GLOB_RECURSE js_sources CONFIGURE_DEPENDS
            "${js_project_dir}/TypeScript/*.ts"
    )

    # Build JS bundle
    add_custom_command(
            OUTPUT "${js_input}"
            COMMAND "${CMAKE_COMMAND}"
            "-DNODE_EXECUTABLE=${NODE_EXECUTABLE}"
            "-DFRONTEND_BUILD_SCRIPT=${frontend_build_script}"
            "-DJS_PROJECT_DIR=${js_project_dir}"
            "-DJS_STAMP_FILE=${js_stamp_file}"
            "-DJS_OUTPUT=${js_input}"
            -P "${CMAKE_SOURCE_DIR}/.cmake/Build.InfiniFrameJs.Impl.cmake"
            DEPENDS
            ${js_sources}
            "${js_project_dir}/package.json"
            "${repository_root}/package.json"
            "${repository_root}/pnpm-workspace.yaml"
            "${repository_root}/pnpm-lock.yaml"
            "${js_project_dir}/tsconfig.json"
            "${js_project_dir}/vite.config.dev.ts"
            "${js_project_dir}/vite.config.prod.ts"
            "${frontend_build_script}"
            "${CMAKE_SOURCE_DIR}/.cmake/Build.InfiniFrameJs.Impl.cmake"
            COMMENT "Building JS: ${js_input}"
            VERBATIM
    )

    set(js_build_target "${target_name}_InfiniFrameJsBuild")

    add_custom_target(${js_build_target}
            DEPENDS ${js_input}
    )

    # Embed JS into C++
    add_custom_command(
            OUTPUT ${header_output} ${source_output}
            COMMAND ${CMAKE_COMMAND}
            -DINPUT=${js_input}
            -DOUTPUT_HEADER=${header_output}
            -DOUTPUT_SOURCE=${source_output}
            -P "${CMAKE_SOURCE_DIR}/.cmake/Embed.InfiniFrameJs.Impl.cmake"
            DEPENDS
            ${js_input}
            ${CMAKE_SOURCE_DIR}/.cmake/Embed.InfiniFrameJs.Impl.cmake
            COMMENT "Embedding JS: ${js_input}"
            VERBATIM
    )

    set(gen_target "${target_name}_InfiniFrameJsGen")

    add_custom_target(${gen_target}
            DEPENDS ${header_output} ${source_output}
    )

    # Ensure correct build order
    add_dependencies(${gen_target} ${js_build_target})
    add_dependencies(${target_name} ${gen_target})

    # Attach generated source to target
    target_sources(${target_name} PRIVATE ${source_output})

    target_include_directories(${target_name} BEFORE PRIVATE
            "${embed_dir}"
    )
endfunction()
