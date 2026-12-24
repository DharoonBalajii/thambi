# For R8, which makes the release build small. The plugins bring their own rules
# (flutter_local_notifications since version 19), and Android keeps the classes named in the manifest.

# An error in Android's own log still names the file and line.
-keepattributes SourceFile,LineNumberTable
