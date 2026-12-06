import {unsafeStatic} from "lit/static-html.js";
import {version} from "../../../custom_components/mealplanner/manifest.json";

// A browser tab can retain the previous release's custom elements after HA restarts.
const suffix = version.replaceAll(".", "-");
export const panelName = `mealplanner-panel-${suffix}`;
export const workspaceName = `mealplanner-workspace-${suffix}`;
export const calendarName = `mealplanner-calendar-${suffix}`;
export const managementName = `mealplanner-management-${suffix}`;
export const managementTag = unsafeStatic(managementName);
export const diagnosticsName = `mealplanner-diagnostics-${suffix}`;
export const diagnosticsTag = unsafeStatic(diagnosticsName);
export const workspaceTag = unsafeStatic(workspaceName);
export const calendarTag = unsafeStatic(calendarName);
