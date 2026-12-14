// WiredCast receives Y4M through a byte pipe. GStreamer's y4menc writes
// one stream header even when the upstream I420 caps change mid-stream.
// Prepend a new header at the first output buffer of each new size.
#pragma once
#include <gst/gst.h>

typedef struct {
    GstPad *input;
    gint width, height;
} WiredCastFormat;

static void wiredcast_free_format(gpointer data) {
    WiredCastFormat *format = data;
    gst_object_unref(format->input);
    g_free(format);
}

static GstPadProbeReturn wiredcast_frame(GstPad *pad, GstPadProbeInfo *info, gpointer data) {
    (void)pad;
    WiredCastFormat *format = data;
    GstCaps *caps = gst_pad_get_current_caps(format->input);
    if (!caps) return GST_PAD_PROBE_OK;
    const GstStructure *raw = gst_caps_get_structure(caps, 0);
    gint w = 0, h = 0;
    gboolean valid = gst_structure_get_int(raw, "width", &w) &&
                     gst_structure_get_int(raw, "height", &h) &&
                     g_strcmp0(gst_structure_get_string(raw, "format"), "I420") == 0;
    gst_caps_unref(caps);
    if (!valid || w < 2 || h < 2 || ((w | h) & 1)) return GST_PAD_PROBE_OK;
    if (format->width && (format->width != w || format->height != h)) {
        gchar *line = g_strdup_printf("YUV4MPEG2 W%d H%d C420mpeg2\n", w, h);
        gsize length = strlen(line);
        GstBuffer *frame = gst_buffer_make_writable(GST_PAD_PROBE_INFO_BUFFER(info));
        GST_PAD_PROBE_INFO_DATA(info) = frame;
        gst_buffer_prepend_memory(frame, gst_memory_new_wrapped(GST_MEMORY_FLAG_READONLY,
                                  line, length, 0, length, line, g_free));
    }
    format->width = w;
    format->height = h;
    return GST_PAD_PROBE_OK;
}

static void wiredcast_track_format(GstElement *pipeline) {
    GstIterator *encoders = gst_bin_iterate_all_by_element_factory_name(GST_BIN(pipeline), "y4menc");
    GValue value = G_VALUE_INIT;
    while (gst_iterator_next(encoders, &value) == GST_ITERATOR_OK) {
        GstElement *encoder = g_value_get_object(&value);
        GstPad *out = gst_element_get_static_pad(encoder, "src");
        WiredCastFormat *format = g_new0(WiredCastFormat, 1);
        format->input = gst_element_get_static_pad(encoder, "sink");
        gst_pad_add_probe(out, GST_PAD_PROBE_TYPE_BUFFER, wiredcast_frame, format, wiredcast_free_format);
        gst_object_unref(out);
        g_value_unset(&value);
    }
    gst_iterator_free(encoders);
}
