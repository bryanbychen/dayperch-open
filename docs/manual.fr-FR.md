# Guide de Dayperch

## 01   Organiser sa journée

Au premier lancement, la visite vous invite à utiliser les commandes mises en évidence. Essayez une tâche fictive, changez de vue et ouvrez une rubrique du guide. Les exercices ne modifient pas vos données. Vous pouvez passer une étape, quitter la visite ou la relancer depuis l’Aide.

Dans Calendrier et tâches, choisissez une date puis ajoutez un événement ou une tâche. Un événement a un début et éventuellement une fin ; une tâche peut être cochée. Pour un événement qui passe minuit, ouvrez Dates et catégorie et choisissez une date de fin ultérieure. L’agenda à venir couvre 7, 14 ou 31 jours. Pour compter le temps de travail, définissez une durée prévue puis lancez le minuteur manuellement.

Dans les vues Jour et Semaine, faites glisser un événement local non récurrent, ou déplacez son bord pour changer sa durée. L’aperçu indique le nouvel horaire. Échap annule avant l’enregistrement ; Ctrl+Z annule le dernier déplacement s’il peut encore être rétabli. Les événements en lecture seule ne sont pas modifiés.

Faites glisser une tâche depuis la boîte de réception vers la grille, ou sélectionnez-la et appuyez sur Entrée. Ajouter ou retirer un créneau ne crée pas une deuxième tâche et ne modifie pas son échéance. Dans l’éditeur de tâche, vous pouvez ajouter plusieurs créneaux sans chevauchement. La répétition après achèvement crée l’échéance suivante sans recopier les créneaux ni le temps saisi.

L’exercice place une tâche fictive puis ajoute un second créneau à cette même tâche. Il indique aussi l’emplacement de la sauvegarde, sans ouvrir de fichier. Changez la langue dans les paramètres ; les libellés manquants restent en anglais.

À côté des paramètres, ouvre Personnalisation pour choisir le thème de l’application, la couleur d’accent, le fond intégré des panneaux et son opacité. Ce réglage ne change pas le fond d’écran : le texte et les commandes restent opaques. Par défaut, la police de l’interface suit la langue ; si le choix n’est pas pris en charge, une police de remplacement s’affiche. Après l’aperçu, enregistre ou annule les changements. La police des événements reste inchangée.

Les blocs de travail indiquent l’heure prévue, mais n’envoient pas de notification au démarrage. Les rappels facultatifs concernent les échéances des tâches et les événements du calendrier.

## 02   Importer et mettre à jour un calendrier

Ajoutez un fichier .ics dans les paramètres des calendriers. Vérifiez le calendrier dans l’aperçu avant de l’importer. Dayperch garde une copie chiffrée : les modifications locales ne sont pas réécrites dans le fichier d’origine. Utilisez Synchroniser maintenant pour actualiser les sources locales et les abonnements ; en cas d’erreur, réessayez uniquement la source concernée.

## 03   S’abonner à un calendrier

Ajoutez un abonnement, choisissez le fournisseur et suivez les instructions pour obtenir son lien de calendrier. N’utilisez qu’un lien HTTPS ou webcal de confiance. Un lien privé donne accès au calendrier : ne le publiez pas et ne le joignez pas à un rapport. Dayperch conserve le lien chiffré sur ce PC ; il ne permet que la lecture.

## 04   Synchroniser et réessayer

Pour utiliser la synchronisation bidirectionnelle expérimentale, active le mode développeur dans les paramètres de comportement et enregistre. La désactivation masque les commandes et bloque les nouvelles requêtes. La copie en lecture seule, l’autorisation et les modifications en attente sont conservées. Les abonnements en lecture seule ne changent pas.

La synchronisation des abonnements et la synchronisation de test Google sont distinctes. Avec un compte de test dédié, associez le calendrier secondaire créé par Dayperch. Si une tentative précédente a pu le créer, essayez de le récupérer au lieu d’en créer un autre. Les calendriers principaux et les calendriers de travail ne sont pas des cibles d’écriture.

Le panneau indique les éléments en attente, en échec ou en conflit, ainsi que la dernière synchronisation complète. Pour vérifier Google sans envoyer vos changements, choisissez Lire Google sans envoyer de changements. Une modification reste sur ce PC tant que vous ne la synchronisez pas ; vous pouvez réessayer un seul élément. Si l’autorisation expire, reconnectez le même compte : ni les changements ni les conflits ne sont effacés ou envoyés par la reconnexion. En cas de conflit, comparez les versions avant de choisir. Seuls les événements du calendrier de test sont synchronisés ; les tâches et leurs créneaux restent locaux.

## 05   Paramètres, catégories et organisation

Dans Paramètres → Catégories, ajoutez, renommez ou archivez une catégorie et choisissez sa couleur. Une couleur explicite d’événement prévaut sur celle de sa catégorie ; sans catégorie colorée, la couleur du calendrier s’applique. Les catégories locales sont distinctes des libellés Google.

Consultez les plages libres dans vos horaires de travail. Vous pouvez inclure une marge entre réunions pour évaluer un créneau sans changer les événements. Au moment de clôturer la journée, choisissez quels créneaux de tâches inachevées reporter au prochain jour de travail ; les échéances ne bougent pas. Activez la confidentialité de présentation avant de partager l’écran si vous souhaitez masquer les détails couverts par cette option. Elle ne bloque pas les captures d’écran.

## 06   Rappels

Réglez le délai des notifications sous les paramètres des abonnements et des rappels. Les notifications sont émises pendant que Dayperch fonctionne, pour les calendriers visibles et les plans personnels concernés. Les éléments sur toute la journée démarrent à 09 h pour ce calcul. Vous pouvez reporter une notification de cinq minutes.

## 07   Parcourir les dates

Dans Paramètres → Calendriers, l’actualisation des abonnements ICS est réglée sur 10 minutes dans un nouveau profil. La synchronisation manuelle reste disponible si vous coupez l’actualisation automatique. Le fournisseur peut publier les modifications plus tard.

Choisissez Jour, Semaine ou Mois : la date sélectionnée est conservée. Dans le mois, les symboles ou lignes courtes signalent les événements et « +N » en affiche d’autres ; choisissez une date pour ouvrir sa journée. Dans la grille horaire, Jour et Semaine utilisent la même échelle initiale de 68 pixels logiques par heure. Ctrl+molette adapte l’échelle et mémorise votre choix sur ce PC. Les flèches du sélecteur de dates changent le mois affiché, pas la date choisie, tant que vous ne sélectionnez pas un jour.

## 08   Personnaliser le widget

Dans « Widget de bureau » ou dans « Apparence du widget » dans les paramètres, ajuste la police de l’agenda et l’opacité du widget. L’opacité ne modifie que son fond. Dans « Disposition », ajuste sa taille et ses coins ; « Dates seules » se limite aux dates et aux points d’événements. Enregistre les paramètres pour conserver les modifications. Le thème général et la couleur d’accent se règlent uniquement dans « Personnalisation ».

## 09   Déplacer, rétablir ou quitter

Faites glisser la date pour déplacer le widget. Verrouillez-le avant d’autoriser le passage des clics. En cas de difficulté, ouvrez la zone de notification et choisissez de rétablir le widget : le passage des clics est désactivé. Utilisez Quitter Dayperch dans le menu ou les réglages pour arrêter aussi le processus de notification.

## 10   Langue, commentaires et données locales

Choisissez votre langue dans les paramètres. Pour préparer un commentaire, ouvrez Aide ou le menu de notification, choisissez Problème ou Suggestion, et relisez l’aperçu avant de le copier. Rien n’est envoyé automatiquement et aucun agenda, journal, identifiant ou capture n’est joint.

Ouvrez Aide → Sauvegarde locale. La sauvegarde contient les plans et paramètres enregistrés, pas les abonnements, calendriers importés ou autorisations Google. Les plans restent chiffrés pour le compte Windows d’origine sur la même machine. Inspectez d’abord la sauvegarde : la restauration produit un dossier séparé. Pour l’appliquer, quittez complètement Dayperch, copiez les deux fichiers d’origine en lieu sûr, puis suivez le chemin de profil indiqué. Pour revenir en arrière, quittez l’application et remettez les originaux. N’installez pas les fichiers d’un profil récent dans un ancien exécutable.
