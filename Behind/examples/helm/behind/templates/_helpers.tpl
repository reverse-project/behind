{{- define "behind.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "behind.fullname" -}}
{{- if .Values.fullnameOverride -}}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- $name := default .Chart.Name .Values.nameOverride -}}
{{- if contains $name .Release.Name -}}
{{- .Release.Name | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- printf "%s-%s" .Release.Name $name | trunc 63 | trimSuffix "-" -}}
{{- end -}}
{{- end -}}
{{- end -}}

{{- define "behind.labels" -}}
helm.sh/chart: {{ printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "behind.selectorLabels" -}}
app.kubernetes.io/name: {{ include "behind.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "behind.resourceName" -}}
{{- include "behind.fullname" . | trunc 55 | trimSuffix "-" -}}
{{- end -}}

{{- define "behind.suffixedName" -}}
{{- $suffix := printf "-%s" .suffix -}}
{{- $maxPrefix := int (sub 63 (len $suffix)) -}}
{{- $prefix := include "behind.fullname" .root | trunc $maxPrefix | trimSuffix "-" -}}
{{- printf "%s%s" $prefix $suffix -}}
{{- end -}}

{{- define "behind.backendSecretName" -}}
{{- include "behind.suffixedName" (dict "root" . "suffix" "backend") -}}
{{- end -}}
